using System.Diagnostics;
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

    /// <summary>
    /// How long a navigation may take before the read gives up and says so. It used to be 45 seconds,
    /// which is a quarter of a minute of silence per page on a census of hundreds; a poe.ninja page
    /// either lands inside this or is a page this run does not have.
    /// </summary>
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(25);

    /// <summary>How long the script gets to build the table after the document lands.</summary>
    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long the platform browser gets to exist before a read gives up on it. The view is in the
    /// frame from the first layout, but its CoreWebView2 is created asynchronously and only once - a
    /// read that arrives first is a read with nowhere to run, which is what "Failed because a valid
    /// CoreWebView2 is not present" is saying.
    /// </summary>
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a hovered tile gets to open its tooltip before the walk gives up on it.
    ///
    /// It is a ceiling, not a wait: the tooltip usually appears inside one or two frames, and the read
    /// returns the moment it does. The old walk slept a flat 220 ms per tile, which is 2.6 s of pure
    /// sleep on a build with twelve jewels - and a census of a hundred pages is that multiplied by the
    /// count of builds.
    /// </summary>
    private static readonly TimeSpan TooltipWait = TimeSpan.FromMilliseconds(700);

    /// <summary>
    /// How many item tiles one character page will hover. A build's equipment, its flasks and its
    /// jewels fit inside this; the cap exists so a page that renders a whole stash tab cannot turn one
    /// character into a minute of hovering.
    /// </summary>
    private const int ItemTileCap = 40;

    /// <summary>
    /// How many of the first tiles have to be jewels before the rest of the page is left alone.
    /// </summary>
    private const int JewelTileBudget = 14;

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
            // the browser is asked for before anything is evaluated in it: ExecuteScriptAsync on a
            // WebView2 whose core has not been created throws, and that exception used to come out of
            // the census as "Watcher's Eye census failed" with no page read at all
            if (!await EnsureCoreAsync(view, cancellationToken).ConfigureAwait(false))
            {
                Log?.Invoke(
                    $"read {relativePath}: the hidden browser has no CoreWebView2 after " +
                    $"{ReadyTimeout.TotalSeconds:0}s - nothing was read");
                return string.Empty;
            }

            var url = "https://poe.ninja/" + relativePath.TrimStart('/');

            // asking for the page that is already loaded sets the same Source and fires no navigation at
            // all, so the read sat out the whole timeout and came back empty - which is how a character
            // that appears under two gems failed the second time it was asked for
            var current = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync("location.href")).ConfigureAwait(false));

            if (string.Equals(current.Trim(), url, StringComparison.OrdinalIgnoreCase))
            {
                Log?.Invoke($"page {relativePath}: already loaded, reading it again");
                return await SettleAsync(view, relativePath, Stopwatch.StartNew(), cancellationToken)
                    .ConfigureAwait(false);
            }

            var landed = new TaskCompletionSource<WebNavigationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnNavigated(object? sender, WebNavigatedEventArgs args) => landed.TrySetResult(args.Result);

            view.Navigated += OnNavigated;
            try
            {
                var started = Stopwatch.StartNew();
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
                    Log?.Invoke(
                        $"page {relativePath}: never landed within {NavigationTimeout.TotalSeconds:0}s " +
                        $"({started.ElapsedMilliseconds} ms)");
                    return string.Empty;
                }

                if (result != WebNavigationResult.Success)
                {
                    Log?.Invoke($"page {relativePath}: navigation said {result}");
                    return string.Empty;
                }

                return await SettleAsync(view, relativePath, started, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                view.Navigated -= OnNavigated;
            }
        }
        catch (InvalidOperationException ex)
        {
            // the view went away under the read - a window closed, or a navigation that tore the
            // document down. One page is not the census: say which one and keep going.
            Log?.Invoke($"read {relativePath}: the browser refused - {ex.Message.Split('\n')[0]}");
            return string.Empty;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Waits for the platform WebView2 to exist and creates its core if nobody has yet.
    ///
    /// A MAUI WebView on Windows is a handler wrapping a WinUI <c>WebView2</c>, and that control
    /// creates its <c>CoreWebView2</c> asynchronously - on the first navigation, or when it is asked
    /// to. Evaluating a script in the gap throws <c>InvalidOperationException: ExecuteScriptAsync():
    /// Failed because a valid CoreWebView2 is not present</c>, which is an exception a read should
    /// never have let out of the building.
    /// </summary>
    private static async Task<bool> EnsureCoreAsync(WebView view, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + ReadyTimeout;

        while (DateTimeOffset.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            var ready = await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (view.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 platform)
                {
                    return false;
                }

                if (platform.CoreWebView2 is null)
                {
                    try
                    {
                        await platform.EnsureCoreWebView2Async();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                    {
                        // "the control is not in a visual tree" and friends: not ready yet, ask again
                        return false;
                    }
                }

                return platform.CoreWebView2 is not null;
            }).ConfigureAwait(false);

            if (ready)
            {
                return true;
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// Lets the page finish drawing and takes what the read is for: the item tooltips on a character
    /// page, the table and rails on a builds page.
    ///
    /// The two are different pages with different work, and doing the builds page's work on a character
    /// page is what made a census of a hundred pages take the better part of an hour: the table wait
    /// alone sat out its entire fifteen-second timeout on every character, waiting for a table that
    /// page does not have.
    /// </summary>
    private async Task<string> SettleAsync(
        WebView view,
        string relativePath,
        Stopwatch started,
        CancellationToken cancellationToken)
    {
        if (relativePath.Contains("/character/", StringComparison.OrdinalIgnoreCase))
        {
            // before hovering anything: does this page carry its items as data? Every equipped item with
            // its explicitMods, clusters and eyes alike, in the payload the cluster screen has been
            // reading all along. A page that does needs no pointer, no tooltip and no hover walk - and
            // that is every page whose character the site pre-parsed.
            var before = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync("document.documentElement.outerHTML")).ConfigureAwait(false));

            var payload = CountIn(before, "\"explicitMods\"") + CountIn(before, "&quot;explicitMods&quot;");

            if (payload > 0)
            {
                Log?.Invoke(
                    $"page {relativePath}: the document carries {payload} explicitMods - the items are in the " +
                    "payload, so nothing is hovered");
            }
            else
            {
                await WaitForItemsAsync(view, cancellationToken).ConfigureAwait(false);
                await HarvestItemTextsAsync(view, cancellationToken).ConfigureAwait(false);
            }

            await LogBuildCodeAsync(view).ConfigureAwait(false);
        }
        else
        {
            await WaitForTableAsync(view, cancellationToken).ConfigureAwait(false);
            await SelectClusterAsync(view, cancellationToken).ConfigureAwait(false);

            // the rails are virtualized: only the rows on screen exist in the document, so a page that
            // lists hundreds of gems hands back the dozen it happens to be showing - which is how a
            // league with more than twelve gems at one percent read as exactly twelve
            await HarvestRailsAsync(view, cancellationToken).ConfigureAwait(false);
        }

        var html = await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync("document.documentElement.outerHTML")).ConfigureAwait(false);

        var landedOn = await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync("location.href + ' | ' + document.title")).ConfigureAwait(false);

        var document = Unquote(html);
        Log?.Invoke(
            $"page {relativePath}: landed on {Unquote(landedOn)}, {document.Length:N0} chars, " +
            $"{started.ElapsedMilliseconds} ms");

        return document;
    }

    /// <summary>
    /// Walks every rail on the page to its end and puts the rows it saw back into the lists they came
    /// from. The rails are virtualized: the document holds the rows currently on screen, which is why a
    /// league with more than twelve gems at one percent read as exactly twelve, and why a passives rail of
    /// hundreds read as a dozen.
    ///
    /// Nothing here looks for a heading. The previous walk did, on an <c>h2[title]</c> this app assumed
    /// from memory, and when that selector matched nothing the walk quietly did nothing at all - a
    /// harvested rail and an untouched one looked exactly alike. This one walks whatever lists the page
    /// actually has, and says how many it found.
    /// </summary>
    private async Task HarvestRailsAsync(WebView view, CancellationToken cancellationToken)
    {
        var seen = new Dictionary<int, Dictionary<string, string>>();
        var lists = 0;
        var steps = 0;
        var stalled = 0;
        var before = 0;

        for (var step = 0; step < 18; step++)
        {
            var batch = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(RailsStep())).ConfigureAwait(false));

            var (moved, rows, count) = RailsBatch(batch);
            lists = Math.Max(lists, count);
            foreach (var (index, name, percent) in rows)
            {
                if (!seen.TryGetValue(index, out var rowsOfList))
                {
                    rowsOfList = new Dictionary<string, string>(StringComparer.Ordinal);
                    seen[index] = rowsOfList;
                }

                rowsOfList[name] = percent;
            }

            steps++;

            // the walk ends when the page stops handing over new rows, not when a scroll position
            // changes: a list that scrolls by wheel, or not at all, still says whether it has more
            var now = seen.Sum(pair => pair.Value.Count);
            stalled = now == before ? stalled + 1 : 0;
            before = now;

            if (stalled >= 2 || moved == 0 && stalled >= 1)
            {
                break;
            }

            // the list re-renders a frame after the scroll; asking sooner reads the same rows twice
            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        var total = seen.Sum(pair => pair.Value.Count);
        if (total == 0)
        {
            Log?.Invoke($"rails: no rows found on the page ({lists} lists seen)");
            return;
        }

        var added = Unquote(await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync(RailsRestore(seen))).ConfigureAwait(false));

        Log?.Invoke($"rails: {lists} lists, {total} rows over {steps} screens, {added} put back");
    }

    /// <summary>One screen down every list, with the rows each list is showing first.</summary>
    private static string RailsStep() => """
        (() => {
          const lists = [...document.querySelectorAll('[data-filter-list]')];
          const rows = [];
          let moved = 0;
          lists.forEach((list, index) => {
            for (const row of list.querySelectorAll('[data-filter-key]')) {
              const percent = row.querySelector('.filter-percentage');
              rows.push([index, row.getAttribute('data-filter-key'), percent ? percent.textContent.trim() : '']);
            }
            // the nearest element that is actually taller than it shows, whatever its overflow says: the
            // rails scroll, and a list whose overflow is pronounced hidden still answers scrollTop - the
            // test for "can this scroll" is the content, not the style
            let box = list;
            for (let up = 0; up < 12 && box; up++) {
              if (box.scrollHeight > box.clientHeight + 8) { break; }
              box = box.parentElement;
            }
            if (!box || (box === list && list.scrollHeight <= list.clientHeight + 8)) {
              // a list that cannot be scrolled by its own offset may still answer a wheel: the rails are
              // desktop lists, and this is what a reader's own wheel does to them
              list.dispatchEvent(new WheelEvent('wheel', { deltaY: 600, bubbles: true }));
              moved++;
              return;
            }
            const before = box.scrollTop;
            box.scrollTop = Math.min(box.scrollHeight, before + Math.max(140, box.clientHeight - 30));
            box.dispatchEvent(new Event('scroll', { bubbles: true }));
            if (box.scrollTop !== before) { moved++; }
          });
          return JSON.stringify({ moved: moved, lists: lists.length, rows: rows });
        })()
        """;

    /// <summary>Every row the walk saw, put back into its own list, and the page left scrolled to the top.</summary>
    private static string RailsRestore(Dictionary<int, Dictionary<string, string>> rows)
    {
        var literal = JsonSerializer.Serialize(rows);
        return $$"""
            (() => { try {
              const data = {{literal}};
              const lists = [...document.querySelectorAll('[data-filter-list]')];
              let added = 0;
              for (const key of Object.keys(data)) {
                const list = lists[Number(key)];
                if (!list) { continue; }
                let host = list.querySelector('#forever-exiled-rail');
                if (!host) {
                  host = document.createElement('div');
                  host.id = 'forever-exiled-rail';
                  list.appendChild(host);
                }
                for (const name of Object.keys(data[key])) {
                  if (list.querySelector('[data-filter-key="' + CSS.escape(name) + '"]')) { continue; }
                  const row = document.createElement('div');
                  row.className = 'filter-list-item';
                  row.setAttribute('data-filter-key', name);
                  const label = document.createElement('span');
                  label.title = name;
                  label.textContent = name;
                  const share = document.createElement('span');
                  share.className = 'filter-percentage';
                  share.textContent = data[key][name];
                  row.append(label, share);
                  host.appendChild(row);
                  added++;
                }
              }
              for (const list of lists) {
                let box = list;
                for (let up = 0; up < 12 && box; up++) {
                  if (box.scrollHeight > box.clientHeight + 8) { break; }
                  box = box.parentElement;
                }
                if (box) { box.scrollTop = 0; }
              }
              return String(added);
              } catch (error) { return 'error: ' + error.message; }
            })()
            """;
    }

    /// <summary>What one walk step returned: whether anything moved, its rows, and how many lists exist.</summary>
    private static (int Moved, List<(int Index, string Name, string Percent)> Rows, int Lists) RailsBatch(string json)
    {
        var rows = new List<(int, string, string)>();
        if (json.Length == 0 || json[0] != '{')
        {
            return (0, rows, 0);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var moved = root.TryGetProperty("moved", out var movedValue) && movedValue.TryGetInt32(out var count) ? count : 0;
            var lists = root.TryGetProperty("lists", out var listsValue) && listsValue.TryGetInt32(out var total) ? total : 0;

            if (root.TryGetProperty("rows", out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in array.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 3)
                    {
                        continue;
                    }

                    var index = row[0].TryGetInt32(out var at) ? at : -1;
                    var name = row[1].GetString() ?? string.Empty;
                    var percent = row[2].GetString() ?? string.Empty;

                    if (index >= 0 && name.Length > 0)
                    {
                        rows.Add((index, name, percent));
                    }
                }
            }

            return (moved, rows, lists);
        }
        catch (JsonException)
        {
            // a step that is not JSON is a page this walk cannot read; the document still reads
            return (0, rows, 0);
        }
    }

    /// <summary>
    /// Every item tile a character page draws, as a JavaScript expression that hands them back.
    ///
    /// It used to be three CSS selectors for three ways of spelling a jewel - "Cluster Jewel",
    /// "Watcher", "Prismatic Jewel" - and that was a guess about the site's alt text rather than a
    /// reading of its markup: a build could wear a Watcher's Eye, the jewels could be found, and the
    /// eye would still be missing because its tile was labelled something this app never asked for.
    /// Zero eyes across a hundred pages is not a rare outcome, it is a selector that does not match.
    ///
    /// So the walk takes the tiles the page actually draws: any image inside a tooltip trigger, plus
    /// anything whose alt names a jewel. Every one of them is an item, every item's text is in its
    /// tooltip, and the parsers decide afterwards what each one is. That also means the walk no longer
    /// needs to know which items exist - the rare items and flask screens will read the same way.
    /// </summary>
    private const string TileList = """
        (() => {
          const seen = new Set();
          const out = [];
          // any image inside a tooltip trigger is an item: a tile with no alt at all is still an item,
          // and requiring one was a second way of losing the jewel this walk exists to read
          const candidates = document.querySelectorAll(
            '[data-tooltip-trigger] img, img[alt*="Jewel"], img[alt*="Watcher"]');
          const jewel = (tile) => {
            const image = tile.querySelector('img[alt]');
            const alt = image ? (image.getAttribute('alt') || '').toLowerCase() : '';
            return alt.indexOf('jewel') >= 0 || alt.indexOf('watcher') >= 0;
          };
          for (const image of candidates) {
            const tile = image.closest('[data-tooltip-trigger]') || image.parentElement;
            if (!tile || seen.has(tile)) { continue; }
            seen.add(tile);
            out.push(tile);
          }
          // jewels first: they are the tiles the cluster and eye screens read, so a walk that opens
          // with a dozen of them can stop there instead of hovering a whole equipment panel to find none
          return out.sort((a, b) => (jewel(b) ? 1 : 0) - (jewel(a) ? 1 : 0));
        })()
        """;

    /// <summary>
    /// How many of the page's tiles name a jewel in their alt text. A page whose tiles carry no alt at
    /// all is a page whose jewels this walk cannot pick out in advance - for that one it hovers the lot,
    /// because a guess about alt text is what lost the eye in the first place.
    /// </summary>
    private static string JewelTilesNamed() => $$"""
        (() => {
          const tiles = {{TileList}};
          let named = 0;
          for (const tile of tiles) {
            const image = tile.querySelector('img[alt]');
            const alt = image ? (image.getAttribute('alt') || '').toLowerCase() : '';
            if (alt.indexOf('jewel') >= 0 || alt.indexOf('watcher') >= 0) { named++; }
          }
          return String(named);
        })()
        """;

    /// <summary>
    /// Waits for a character page's items to be drawn - the character-page half of
    /// <see cref="WaitForTableAsync"/>, same reason and different evidence: this page renders its
    /// equipment as tiles, and the first tile is the page saying it is ready.
    /// </summary>
    private static async Task WaitForItemsAsync(WebView view, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + RenderTimeout;
        while (DateTimeOffset.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            var tiles = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync($"String(({TileList}).length)")).ConfigureAwait(false));

            if (int.TryParse(tiles, out var count) && count > 0)
            {
                return;
            }

            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// How long the page's Path of Building import code is, when it has one.
    ///
    /// That code carries every item of the build as text - name, base and modifiers - which is the one
    /// place on this page where a jewel's modifiers exist as words instead of in a hover card. Whether
    /// it is in the document at all is a question only the page can answer, so the read asks and says:
    /// a number here means the next build can stop hovering, zero means it cannot.
    /// </summary>
    private async Task LogBuildCodeAsync(WebView view)
    {
        const string probe = """
            (() => {
              let longest = 0;
              for (const element of document.querySelectorAll('textarea, input, [data-pob], code, pre')) {
                const value = element.value || element.getAttribute('data-pob') || element.textContent || '';
                if (value.length > longest) { longest = value.length; }
              }
              return String(longest);
            })()
            """;

        try
        {
            var text = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(probe)).ConfigureAwait(false));

            Log?.Invoke(
                int.TryParse(text, out var longest) && longest > 500
                    ? $"pob: this page carries an import code of {longest:N0} chars - every item in it as text"
                    : $"pob: no import code in the page (longest text field {text} chars)");
        }
        catch (InvalidOperationException)
        {
            // the view went away under the read; the harvest above already reported the page
        }
    }

    /// <summary>
    /// Reads the item tooltips on a character page. The page draws its items as tiles and keeps what
    /// they are in a tooltip that only exists while the pointer is over one - there is no payload in
    /// the document at all, which is why nineteen cluster jewels rendered and the model was never found.
    ///
    /// Each tile is hovered in turn and its tooltip text copied into the document, where the parsers can
    /// read it: the app reads what the site draws, it does not call anything to get it. Every item is
    /// read, not only the jewels, because the jewels are not the only things a reader may ask about -
    /// and because "which tiles are jewels" was a guess that cost a whole census its answer.
    /// </summary>
    private async Task HarvestItemTextsAsync(WebView view, CancellationToken cancellationToken)
    {
        var countText = Unquote(await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync($"String(({TileList}).length)")).ConfigureAwait(false));

        var count = int.TryParse(countText, out var parsed) ? parsed : 0;
        var hovers = Math.Min(count, ItemTileCap);

        // how many tiles name a jewel decides how far the walk has to go: a page that labels them can be
        // left alone after the jewels, and a page that does not is hovered to the cap
        var namedText = Unquote(await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync(JewelTilesNamed())).ConfigureAwait(false));
        var jewelTiles = int.TryParse(namedText, out var named) ? named : 0;
        var budget = jewelTiles > 0 ? Math.Min(hovers, Math.Max(JewelTileBudget, jewelTiles)) : hovers;
        var alts = new List<string>();
        var texts = new List<string>();
        var namedCards = 0;

        for (var index = 0; index < hovers; index++)
        {
            // the first tiles are the jewels when the page labels them: once one of them has answered as
            // a jewel there is nothing left in the equipment panel this walk needs, and the rest of the
            // page can stay unhovered - which is most of the seconds a page costs
            if (index >= budget && texts.Any(CharacterPageScraper.LooksLikeJewel))
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var hovered = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(HoverTile(index))).ConfigureAwait(false));

            // the tile answers with its alt and the id of the card it opens, one char apart
            var split = hovered.IndexOf('\u0001');
            var alt = split >= 0 ? hovered[..split] : hovered;
            var tooltipId = split >= 0 ? hovered[(split + 1)..] : string.Empty;

            if (tooltipId.Length > 0)
            {
                namedCards++;
            }

            alts.Add(alt.Length > 44 ? alt[..44] + "…" : alt);

            // the tooltip is drawn a frame or two after the pointer arrives, and reading it before it
            // exists is the difference between an empty list and a full one - so it is read until it
            // changes rather than after a sleep long enough for the slowest page
            var text = await ReadTooltipAsync(
                view,
                texts.Count > 0 ? texts[^1] : string.Empty,
                tooltipId,
                cancellationToken).ConfigureAwait(false);

            if (text.Length > 0 && !texts.Contains(text, StringComparer.Ordinal))
            {
                texts.Add(text);
            }
        }

        // the evidence goes into the document with the texts: how many tiles the walk found, so a page
        // that answered with no eye can be told from a page whose items were never looked at
        var literal = JsonSerializer.Serialize(texts);
        await MainThread.InvokeOnMainThreadAsync(
            () => view.EvaluateJavaScriptAsync(InjectItemTexts(literal, count))).ConfigureAwait(false);

        // what was hovered, named: a census that finds no jewel of a kind has to be able to show which
        // tiles it did read, or the next report is another guess about the site's markup
        var tileNames = alts.Count <= 14
            ? string.Join(" | ", alts)
            : string.Join(" | ", alts.Take(14)) + $" | … ({alts.Count} tiles)";

        if (texts.Count == 0)
        {
            Log?.Invoke($"items: {count} tiles, no tooltip text appeared on hover; tiles: {tileNames}");
            return;
        }

        var first = texts[0].Replace("\n", " / ").Replace("\r", " ");
        Log?.Invoke(
            $"items: {count} tiles ({alts.Count} hovered of {hovers} planned, {jewelTiles} named as jewels, " +
            $"{namedCards} named their card), {texts.Count} tooltips read; " +
            $"first: {(first.Length > 200 ? first[..200] + "…" : first)}; tiles: {tileNames}");

        // the eye's own card, by size: a card that came back as four lines is a header and nothing else,
        // and that is the difference between "this build does not wear one" and "the read got the name"
        var eyeBlocks = texts
            .Where(text => text.StartsWith("Watcher's Eye", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (eyeBlocks.Count > 0)
        {
            var lines = eyeBlocks
                .Select(text => text.Split('\n').Count(line => line.Trim().Length > 0))
                .ToList();

            Log?.Invoke(
                $"items: {eyeBlocks.Count} Watcher's Eye block(s), {string.Join(", ", lines)} lines each" +
                (lines.All(line => line < 6) ? " - headers only, the modifiers are in another box" : string.Empty));
        }
    }

    /// <summary>
    /// The tooltip the page is showing, as soon as it differs from the one the last tile opened.
    ///
    /// A tooltip that is still the previous tile's text is a tooltip that has not been re-drawn yet,
    /// and reading it is how a jewel ends up filed under its neighbour's name.
    /// </summary>
    private static async Task<string> ReadTooltipAsync(
        WebView view,
        string previous,
        string tooltipId,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + TooltipWait;
        var script = TooltipText(tooltipId);

        while (DateTimeOffset.UtcNow < deadline)
        {
            var text = Unquote(await MainThread.InvokeOnMainThreadAsync(
                () => view.EvaluateJavaScriptAsync(script)).ConfigureAwait(false));

            if (text.Length > 0 && !string.Equals(text, previous, StringComparison.Ordinal))
            {
                return text;
            }

            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }

        return string.Empty;
    }

    /// <summary>Points the pointer at one item tile, the way a reader's mouse would, and says what it is.</summary>
    private static string HoverTile(int index) => $$"""
        (() => {
          const tiles = {{TileList}};
          const tile = tiles[{{index}}];
          if (!tile) { return ''; }
          const image = tile.querySelector('img[alt]');
          const box = tile.getBoundingClientRect();
          const at = {
            bubbles: true, cancelable: true, view: window,
            clientX: box.left + box.width / 2, clientY: box.top + box.height / 2,
            pointerType: 'mouse', pointerId: 1, isPrimary: true,
          };
          for (const type of ['pointerover', 'pointerenter', 'mouseover', 'mouseenter', 'mousemove']) {
            tile.dispatchEvent(type.startsWith('pointer') ? new PointerEvent(type, at) : new MouseEvent(type, at));
          }
          // the alt, then the id the tile names: the page marks each tile data-tooltip-id="r_1i" and
          // renders its card as #r_1i_tooltip, so the read can ask for that exact card instead of
          // whichever of the boxes on screen happens to be last
          const id = tile.getAttribute('data-tooltip-id')
            || (tile.getAttribute('aria-describedby') || '').replace(/_tooltip$/, '')
            || '';
          return (image ? image.getAttribute('alt') : '?') + String.fromCharCode(1) + id;
        })()
        """;

    /// <summary>
    /// Whatever tooltip the page is showing, as text: the whole card, and only the one the tile named.
    ///
    /// Three rules, each bought with a bad screen. Only one tooltip at a time - the page leaves the
    /// previous tile's card up while the next opens, and joining them made a block that was two items.
    /// The whole card - a card is several boxes, and reading one of them gave back the header alone.
    /// And by name: the tile carries <c>data-tooltip-id</c> and the card is <c>#&lt;id&gt;_tooltip</c>,
    /// which is an identity, not a guess about what is newest. The selectors below remain for a page
    /// that names nothing.
    /// </summary>
    private static string TooltipText(string tooltipId)
    {
        // the id as JS sees it: a quoted string, or null, and never a bare word
        var literal = JsonSerializer.Serialize(tooltipId);

        return $$"""
        (() => {
          const visible = (el) => el.getBoundingClientRect().height > 0;
          const id = {{literal}};
          if (id) {
            const named = document.getElementById(id + '_tooltip') || document.getElementById(id);
            if (named && visible(named)) {
              return (named.innerText || '').trim();
            }
          }

          // the popper wrapper holds one tooltip and everything in it
          const wrappers = [...document.querySelectorAll('[data-radix-popper-content-wrapper]')].filter(visible);
          if (wrappers.length > 0) {
            return (wrappers[wrappers.length - 1].innerText || '').trim();
          }

          // no wrapper: the outermost boxes on screen, so a card's own sections cannot be mistaken
          // for separate tooltips
          const boxes = [...document.querySelectorAll('[role="tooltip"], [data-tooltip-content], .tooltip, [id$="_tooltip"]')]
            .filter(visible);
          const roots = boxes.filter(box => !boxes.some(other => other !== box && box.contains(other)));
          if (roots.length === 0) { return ''; }
          return (roots[roots.length - 1].innerText || '').trim();
        })()
        """;
    }

    /// <summary>The tooltip text put into the document, one block per item, with the walk's own count.</summary>
    private static string InjectItemTexts(string literal, int tiles) => $$"""
        (() => {
          const texts = {{literal}};
          let host = document.getElementById('forever-exiled-items');
          if (!host) {
            host = document.createElement('div');
            host.id = 'forever-exiled-items';
            host.style.display = 'none';
            document.body.appendChild(host);
          }
          host.innerHTML = '';
          host.setAttribute('data-tiles', String({{tiles}}));
          for (const text of texts) {
            const block = document.createElement('pre');
            block.className = 'fe-item';
            block.textContent = text;
            host.appendChild(block);
          }
          return String(texts.length);
        })()
        """;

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
    private static int CountIn(string? text, string needle)
    {
        if (string.IsNullOrEmpty(text) || needle.Length == 0)
        {
            return 0;
        }

        var count = 0;
        var at = text.IndexOf(needle, StringComparison.Ordinal);
        while (at >= 0)
        {
            count++;
            at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
        }

        return count;
    }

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
