using System.Text.Json;
using ForeverExiled.Core.Net;

namespace ForeverExiled.App.Services;

/// <summary>
/// Reads poe.ninja's pages in the app's own browser, and hands back the document it settled on.
/// </summary>
/// <remarks>
/// The site refuses a script and serves a browser, and the difference is the engine - not the user
/// agent, not the client hints, both of which are already sent by the HTTP client and both of which
/// have been tried. So the page is loaded by a real one: a WebView2 on Windows, which is the same
/// engine a tab is, and which also runs the script that builds the table after the document lands.
///
/// The view is attached by the frame once its handler exists; nothing here creates UI. Reads are
/// serialised because one view is one tab, and two navigations on one tab is how a read returns the
/// page before it.
/// </remarks>
public sealed class BrowserPageReader : IPageReader
{
    /// <summary>
    /// The one reader. It is a static instance rather than a container registration because the view
    /// it drives is built by a page, and a page cannot be asked for at composition time.
    /// </summary>
    public static BrowserPageReader Shared { get; } = new();

    /// <summary>Case-insensitive by contract, so this file never depends on the default being one.</summary>
    private static readonly JsonSerializerOptions UnquoteOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>How long a navigation may take before the read gives up and says so.</summary>
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(45);

    /// <summary>How long the script gets to build the table after the document lands.</summary>
    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private WebView? _view;

    public bool IsReady => _view is not null;

    /// <summary>
    /// Where the reads are reported: the path asked for, where the navigation went, and what came back.
    /// A page that answers 404 or bounces to a login renders like any other, so the destination and the
    /// document's own title are the only things that tell a read of the wrong page from an empty one.
    /// </summary>
    public Action<string>? Log { get; set; }

    /// <summary>Hands the reader the frame's hidden view. Called from the frame's constructor.</summary>
    public void Attach(WebView view) => _view = view ?? throw new ArgumentNullException(nameof(view));

    public async Task<string> ReadAsync(string relativePath, CancellationToken cancellationToken)
    {
        if (_view is not { } view)
        {
            return string.Empty;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var url = "https://poe.ninja/" + relativePath.TrimStart('/');
            var landed = new TaskCompletionSource<WebNavigationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnNavigated(object? sender, WebNavigatedEventArgs args) => landed.TrySetResult(args.Result);

            view.Navigated += OnNavigated;
            try
            {
                await MainThread.InvokeOnMainThreadAsync(() => view.Source = url).ConfigureAwait(false);

                WebNavigationResult result;
                try
                {
                    result = await landed.Task
                        .WaitAsync(NavigationTimeout, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // a page that never lands is empty, not fatal: the caller reports what it read and
                    // a sync of thirty skills must not die because one navigation hung
                    Log?.Invoke($"page {relativePath}: never landed within {NavigationTimeout.TotalSeconds:0}s");
                    return string.Empty;
                }

                if (result != WebNavigationResult.Success)
                {
                    Log?.Invoke($"page {relativePath}: navigation said {result}");
                    return string.Empty;
                }

                await WaitForTableAsync(view, cancellationToken).ConfigureAwait(false);
                await SelectClusterAsync(view, cancellationToken).ConfigureAwait(false);

                // the rails are virtualized: only the rows on screen exist in the document, so a page
                // that lists hundreds of gems hands back the dozen it happens to be showing - which is
                // how a league with more than twelve gems at one percent reads as exactly twelve
                await HarvestRailAsync(view, "Main Skills", cancellationToken).ConfigureAwait(false);
                await HarvestRailAsync(view, "Passives", cancellationToken).ConfigureAwait(false);

                var html = await MainThread.InvokeOnMainThreadAsync(
                    () => view.EvaluateJavaScriptAsync("document.documentElement.outerHTML")).ConfigureAwait(false);

                var landedOn = await MainThread.InvokeOnMainThreadAsync(
                    () => view.EvaluateJavaScriptAsync("location.href + ' | ' + document.title")).ConfigureAwait(false);

                var document = Unquote(html);
                Log?.Invoke(
                    $"page {relativePath}: landed on {Unquote(landedOn)}, {document.Length:N0} chars");

                return document;
            }
            finally
            {
                view.Navigated -= OnNavigated;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Walks a virtualized rail to its end and puts what it saw back into the document, in the markup the
    /// rail itself uses, so the read that follows sees a complete rail instead of the viewport's slice.
    /// The rows are appended into the rail's own section, never into the live list: this is a page being
    /// read, not one being driven, and nothing here should change what the reader would see.
    /// </summary>
    private static async Task HarvestRailAsync(WebView view, string title, CancellationToken cancellationToken)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var step = 0; step < 14; step++)
        {
            var batch = await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(RailRows(title))).ConfigureAwait(false);

            foreach (var (name, percent) in ReadPairs(Unquote(batch)))
            {
                seen[name] = percent;
            }

            var scrolled = await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(RailScroll(title))).ConfigureAwait(false);

            if (Unquote(scrolled) != "1")
            {
                break;
            }

            // the list re-renders a frame after the scroll; asking sooner reads the same rows twice
            await Task.Delay(220, cancellationToken).ConfigureAwait(false);
        }

        if (seen.Count == 0)
        {
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync(RailRestore(title, seen))).ConfigureAwait(false);
    }

    /// <summary>The rail's rows as they stand: every name with the share printed beside it.</summary>
    private static string RailRows(string title) => $$"""
        (() => {
          const head = document.querySelector('h2[title="{{title}}"]');
          const section = head ? head.closest('section') : null;
          if (!section) { return '[]'; }
          const rows = [...section.querySelectorAll('[data-filter-key]')].map(row => {
            const percent = row.querySelector('.filter-percentage');
            return [row.getAttribute('data-filter-key'), percent ? percent.textContent.trim() : ''];
          });
          return JSON.stringify(rows);
        })()
        """;

    /// <summary>One screen down the rail's own scroll container, or '0' when it is at the end.</summary>
    private static string RailScroll(string title) => $$"""
        (() => {
          const head = document.querySelector('h2[title="{{title}}"]');
          const section = head ? head.closest('section') : null;
          if (!section) { return '0'; }
          let box = null;
          for (const element of section.querySelectorAll('div')) {
            const style = getComputedStyle(element);
            if ((style.overflowY === 'auto' || style.overflowY === 'scroll')
                && element.scrollHeight > element.clientHeight + 8) { box = element; break; }
          }
          if (!box) { return '0'; }
          const before = box.scrollTop;
          box.scrollTop = Math.min(box.scrollHeight, before + Math.max(120, box.clientHeight - 30));
          box.dispatchEvent(new Event('scroll', { bubbles: true }));
          return box.scrollTop === before ? '0' : '1';
        })()
        """;

    /// <summary>The rows the walk found that the document is no longer showing, put back as markup.</summary>
    private static string RailRestore(string title, Dictionary<string, string> rows)
    {
        var literal = JsonSerializer.Serialize(rows);
        return $$"""
            (() => {
              const pairs = JSON.parse({{literal}});
              const head = document.querySelector('h2[title="{{title}}"]');
              const section = head ? head.closest('section') : null;
              if (!section) { return '0'; }

              // inside the rail's own scrolling body, not beside it: the reader's window onto the rail is
              // that element, so rows appended to the section are rows it never sees - which is how the
              // bottom of the rail, fifteen gems at nought point two percent, came back as the whole list
              let box = null;
              for (const element of section.querySelectorAll('div')) {
                const style = getComputedStyle(element);
                if ((style.overflowY === 'auto' || style.overflowY === 'scroll')
                    && element.scrollHeight >= element.clientHeight) { box = element; break; }
              }
              // the list element itself is what the parsers bound their read to, so that is where the rows
              // go: appended to a scrolling parent instead they sit outside the very window being read
              const list = section.querySelector('[data-filter-list]') || box || section;

              // back to the top first, so the rows the page is showing are the ones it opened with
              if (box) { box.scrollTop = 0; }

              let host = list.querySelector('#forever-exiled-rail');
              if (!host) {
                host = document.createElement('div');
                host.id = 'forever-exiled-rail';
                list.appendChild(host);
              }
              let added = 0;
              for (const name of Object.keys(pairs)) {
                if (list.querySelector('[data-filter-key="' + CSS.escape(name) + '"]')) { continue; }
                const row = document.createElement('div');
                row.className = 'filter-list-item';
                row.setAttribute('data-filter-key', name);
                const label = document.createElement('span');
                label.title = name;
                label.textContent = name;
                const share = document.createElement('span');
                share.className = 'filter-percentage';
                share.textContent = pairs[name];
                row.append(label, share);
                host.appendChild(row);
                added++;
              }
              return String(added);
            })()
            """;
    }

    /// <summary>The name and printed share pairs a rail read returns.</summary>
    private static List<(string Name, string Percent)> ReadPairs(string json)
    {
        var pairs = new List<(string, string)>();
        if (json.Length == 0 || json[0] != '[')
        {
            return pairs;
        }

        try
        {
            foreach (var pair in JsonSerializer.Deserialize<List<List<string>>>(json) ?? new List<List<string>>())
            {
                if (pair is { Count: >= 2 } && !string.IsNullOrWhiteSpace(pair[0]))
                {
                    pairs.Add((pair[0], pair[1]));
                }
            }
        }
        catch (JsonException)
        {
            // a rail read that is not JSON is a rail this walk cannot help; the document still reads
        }

        return pairs;
    }

    /// <summary>
    /// Switches the Passives rail to Cluster, which is the ranking this app reads: the rail defaults to
    /// every passive in the game, and a share of the ladder taken over keystones as well as notables is
    /// a different number from the one the panel means.
    /// </summary>
    private static async Task SelectClusterAsync(WebView view, CancellationToken cancellationToken)
    {
        // the select is the one in the Passives section, not whichever rail has a dropdown first, and
        // it is set through the prototype's own setter: React keeps its own copy of the value, and a
        // plain assignment updates the element while the page goes on showing - and reporting - All
        const string select = """
            (() => {
              const head = document.querySelector('h2[title="Passives"]');
              const section = head ? head.closest('section') : null;
              const pick = section ? section.querySelector('select') : null;
              if (!pick) { return 'none'; }
              if (pick.value === 'Cluster') { return 'cluster'; }
              const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set;
              setter.call(pick, 'Cluster');
              pick.dispatchEvent(new Event('input', { bubbles: true }));
              pick.dispatchEvent(new Event('change', { bubbles: true }));
              return pick.value;
            })()
            """;

        await MainThread.InvokeOnMainThreadAsync(() => view.EvaluateJavaScriptAsync(select)).ConfigureAwait(false);

        // and the rows are read back until the rail has actually changed, because the answer the site
        // gives before it repaints is the keystones the panel is not about
        var first = await FirstKeyAsync(view).ConfigureAwait(false);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Task.Delay(350, cancellationToken).ConfigureAwait(false);
            var now = await FirstKeyAsync(view).ConfigureAwait(false);
            if (now.Length > 0 && !string.Equals(now, first, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
    }

    /// <summary>
    /// A document that arrived with its markup still escaped is a document no parser will recognise:
    /// every tag is a literal backslash-u sequence and every angle bracket is text. The escapes are
    /// undone here rather than in each reader, so a page read once is a page read properly.
    /// </summary>
    private static string Unescape(string text)
    {
        if (text.IndexOf("\\u003", StringComparison.Ordinal) < 0
            && text.IndexOf("\\\"", StringComparison.Ordinal) < 0)
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character != (char)92 || index + 1 >= text.Length)
            {
                builder.Append(character);
                continue;
            }

            var next = text[index + 1];
            if (next == (char)34 || next == (char)92 || next == (char)47)
            {
                builder.Append(next);
                index++;
                continue;
            }

            if (next == 'n')
            {
                builder.Append('\n');
                index++;
                continue;
            }

            if (next == 'r')
            {
                builder.Append('\r');
                index++;
                continue;
            }

            if (next == 't')
            {
                builder.Append('\t');
                index++;
                continue;
            }

            if (next == 'u' && index + 5 < text.Length
                && ushort.TryParse(text[(index + 2)..(index + 6)], System.Globalization.NumberStyles.HexNumber, null, out var code))
            {
                builder.Append((char)code);
                index += 5;
                continue;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>The first row key on the page, which is how a repaint of the rail is noticed.</summary>
    private static async Task<string> FirstKeyAsync(WebView view)
    {
        var key = await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync(
                "(() => { const row = document.querySelector('[data-filter-key]'); " +
                "return row ? row.getAttribute('data-filter-key') : ''; })()")).ConfigureAwait(false);

        return Unquote(key);
    }

    /// <summary>
    /// Waits for the ladder to exist rather than for the load event: the table is built by the page's
    /// own script, so the document is complete while it is still empty.
    /// </summary>
    private static async Task WaitForTableAsync(WebView view, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + RenderTimeout;
        while (DateTimeOffset.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            var rows = await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync("document.querySelectorAll('table tr').length")).ConfigureAwait(false);

            if (int.TryParse(Unquote(rows), out var count) && count > 1)
            {
                return;
            }

            // not a poll for its own sake: the page renders when it renders, and asking again is the
            // only way to know it did
            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Undoes the JSON quoting the Windows handler puts around an evaluated value, so a document does
    /// not come back wrapped in one escaped string literal.
    /// </summary>
    private static string Unquote(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = value!;
        if (text[0] != (char)34)
        {
            // not a JSON string literal, but possibly still escaped: the Windows handler hands back
            // \u003C for every '<' on some pages, and an escaped document parses as nothing at all
            return Unescape(text);
        }

        try
        {
            return Unescape(JsonSerializer.Deserialize<string>(text, UnquoteOptions) ?? string.Empty);
        }
        catch (JsonException)
        {
            return Unescape(text.Trim((char)34));
        }
    }
}
