using System.Diagnostics;
using ForeverExiled.Core.Formatting;
using System.Text;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// Two-phase synchronisation.
///
/// Phase 1 (cheap, ~1 request per tracked skill): read the league aggregate plus the
/// sorted ladder rows, keep every main skill above the popularity threshold and grade it
/// by average / peak DPS.
///
/// Phase 2 (polite, rate-limited): fetch individual character sheets for the top-DPS
/// builds of a skill and extract their cluster jewels. Characters are cached, so the
/// crawl resumes instead of repeating and re-running an analysis gets faster over time.
/// </summary>
public sealed class SyncService
{

    private readonly PoeNinjaClient _client;
    private readonly SnapshotStore _store;

    public SyncService(PoeNinjaClient client, SnapshotStore store)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public PoeNinjaClient Client => _client;

    /// <summary>
    /// True for a name that is a cluster-jewel notable. poe.ninja's per-passive counts arrive as one
    /// of the search response's dimensions and have to be told apart from the buckets that hold
    /// classes or main skills; the mod tables that know the names live with the app's tooltips, so
    /// the knowledge is handed in rather than copied into the crawler.
    /// </summary>
    public Func<string, bool>? IsClusterNotable { get; set; }

    /// <summary>
    /// The notable table's own spelling of a name. A page can say "storm drinker" and the size table is
    /// keyed on "Storm Drinker", so every name read off a page goes through this before it is stored.
    /// </summary>
    public Func<string, string?>? CanonicalNotable { get; set; }

    /// <summary>
    /// What a page-based census records as its version. There is no hash to record: the page is today's
    /// table, which is exactly why the panel says "live ladder" beside figures that came from it.
    /// </summary>
    public const string LivePageVersion = "live-page";

    /// <summary>
    /// How many notables a page has to name before it counts as a ranking. Fewer than three is a page
    /// that happened to mention two jewel names in prose, not a table.
    /// </summary>
    private const int PageRowFloor = 3;

    /// <summary>
    /// How many character pages one gem's tally opens. Each is a browser navigation, so this is the
    /// difference between a card in a minute and a card that never arrives; the share says how many
    /// were read, which is the only honest thing to print when it is not all of them.
    /// </summary>
    private const int CharacterPageCap = 60;

    /// <summary>
    /// How many of a gem's top-DPS builds the Watcher's Eyes census opens: twenty, the depth the tab
    /// was asked for. It is its own number rather than <c>AppSettings.SampleDepth</c> because the two
    /// screens ask different questions of the same ladder: the cluster screen wants a wide sample of
    /// what the gem's builds wear, and a unique jewel that maybe a third of them run needs enough
    /// builds in front of it for the ones that do to be more than a handful.
    /// </summary>
    public const int WatcherSampleDepth = 20;

    /// <summary>
    /// The character-page reads the last eye census made, per gem, for the log the user reads: a
    /// count of builds opened against a count of eyes found is the whole audit trail of a pass.
    /// </summary>
    public int LastEyePagesRead { get; private set; }

    /// <summary>
    /// What the last census asked for: every gem's top <see cref="WatcherSampleDepth"/> builds. Read
    /// against <see cref="LastEyePagesRead"/> it is the one number that says whether the pass was a
    /// census or a handful of pages - and the screen is obliged to print both rather than let a
    /// sample of thirty answer a question about three hundred and sixty.
    /// </summary>
    public int LastEyePagesAsked { get; private set; }

    /// <summary>
    /// Gems whose own ladder page gave neither a row nor a link on the last census. A page that did
    /// not render is not a gem nobody plays, and the builds a previous sync happened to hold for it
    /// are not its top twenty either - so those gems are skipped and counted here instead of being
    /// sampled as if they had answered.
    /// </summary>
    public int LastEyeGemsUnread { get; private set; }

    /// <summary>The last census in one line, for the panel: what was asked, what came back, what not.</summary>
    public string LastEyeCensusNote { get; private set; } = string.Empty;

    /// <summary>
    /// Why the last <see cref="SampleSkillAsync"/> pass stopped early, if it did. Empty when
    /// the pass either finished or had nothing to do.
    /// </summary>
    public string LastSamplingError { get; private set; } = string.Empty;

    public SnapshotStore Store => _store;

    /// <summary>
    /// The browser that reads the site's pages, when the app has one. Set by the frame; null in a
    /// headless run, where the plain HTTP client is the only thing that can be asked and the page
    /// routes answer it with a 403.
    /// </summary>
    public IPageReader? PageReader { get; set; }

    public Task<IndexState> GetLeaguesAsync(CancellationToken cancellationToken) =>
        _client.GetIndexStateAsync(cancellationToken);

    /// <summary>
    /// Reads the notable ranking for one skill off poe.ninja's own builds page and stores it on the
    /// snapshot.
    ///
    /// The page is the only source this app asks. Every builds API route is addressed by a version
    /// hash the site stopped publishing, so those calls were 404s by construction - and the page the
    /// reader is looking at carries no version to go stale in the first place.
    /// </summary>
    /// <returns>True when the skill now has the census; false when nothing usable came back.</returns>
    public async Task<bool> ReadSkillNotablesAsync(
        SnapshotDocument document,
        LeagueInfo league,
        string skillName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(league);
        ArgumentException.ThrowIfNullOrWhiteSpace(skillName);

        var skill = document.Skills.FirstOrDefault(s => string.Equals(s.Name, skillName, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
        {
            return false;
        }

        if (skill.HasLadderNotables)
        {
            return true;
        }

        // The page, and only the page: it carries no version, so it cannot go stale, and it is the
        // same table the reader sees - the API is what 404s the moment the version a snapshot was
        // written against is retired, and that is every snapshot by the next day.
        var read = await ReadPageNotablesAsync(skill, league, cancellationToken).ConfigureAwait(false);
        var page = read.Page;

        if (page.Rows.Count >= PageRowFloor)
        {
            // the page's own count and nothing else: the gem's build count from the snapshot belongs to
            // a ladder the site has already replaced, and dividing a live count by it is how a card
            // ends up saying 100% of 1,923 when it read ten builds
            skill.LadderNotables = page.Rows.ToList();
            skill.LadderBuilds = page.Bench;
            skill.LadderReadBuilds = 0;
            skill.LadderVersion = LivePageVersion;
            _client.Log?.Invoke(
                $"ladder notables: {skill.Name} - {page.Rows.Count} cluster notables on its passives rail, " +
                $"each a share of the {skill.LadderBuilds:N0} builds its page states");
            _store.SaveSnapshot(document);
            return true;
        }

        // No ranking on the ladder itself - it never had one: its columns are the keystones and the
        // numbers. The notables are on the character pages it links to, one build each, so the tally
        // is read page by page. The bench stays the ladder's own count; the shares are of the builds
        // actually opened, which is a number the card prints rather than one it rounds away.
        if (page.Bench > 0)
        {
            var tally = await TallyCharacterNotablesAsync(skill, read.Characters, cancellationToken)
                .ConfigureAwait(false);
            if (tally.Rows.Count > 0)
            {
                skill.LadderNotables = tally.Rows;
                skill.LadderBuilds = page.Bench;
                skill.LadderReadBuilds = tally.Read;
                skill.LadderVersion = LivePageVersion;
                _client.Log?.Invoke(
                    $"ladder notables: {skill.Name} {tally.Rows.Count} notables over {tally.Read} of " +
                    $"{page.Bench} builds read page by page");
                _store.SaveSnapshot(document);
                return true;
            }
        }

        // Nothing else is asked. Every builds route is addressed by a version hash the site stopped
        // publishing, so a call built from one is a 404 by construction - and the ladder page is the
        // page the reader is looking at anyway. What the pages yield is what the card shows.
        _client.Log?.Invoke(
            $"ladder notables: {skill.Name} - the ladder gave {page.Rows.Count} notables and its " +
            $"{read.Characters.Count} character pages gave none, so the card keeps the sample");
        return false;
    }

    /// <summary>
    /// Counts cluster notables across the builds the ladder links to. One page per build, each read in
    /// the browser, each notable counted once per build - the only place the site writes a build's
    /// jewels down. Capped, because a gem can list thousands of builds and the card needs a ranking,
    /// not a census; the cap is printed beside the share so nobody reads a sample as a total.
    /// </summary>
    private async Task<(List<LadderNotable> Rows, int Read)> TallyCharacterNotablesAsync(
        SkillStat skill,
        IReadOnlyList<string> characters,
        CancellationToken cancellationToken)
    {
        var tally = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var read = 0;

        foreach (var link in characters.Take(CharacterPageCap))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var html = await TryReadPageAsync(link, skill, cancellationToken).ConfigureAwait(false);
            if (html.Length == 0)
            {
                continue;
            }

            read++;
            foreach (var name in NotablesPageScraper.NamesIn(html, IsClusterNotable))
            {
                tally[name] = tally.GetValueOrDefault(name) + 1;
            }

            // one line every ten, so a crawl that takes a minute is not a window with nothing in it
            if (read % 10 == 0)
            {
                _client.Log?.Invoke(
                    $"ladder notables: {skill.Name} read {read} character pages, " +
                    $"{tally.Count} notables so far");
            }
        }

        var rows = tally
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new LadderNotable { Name = pair.Key, Count = pair.Value })
            .ToList();

        return (rows, read);
    }

    /// <summary>
    /// The notable ranking out of the site's own page for this gem, and — when the table is only there
    /// once a cluster size is chosen — a second read of whichever link on that page says so.
    /// </summary>
    private async Task<PageResult> ReadPageNotablesAsync(
        SkillStat skill,
        LeagueInfo league,
        CancellationToken cancellationToken)
    {
        var slug = league.Url.Trim('/');
        slug = slug.Contains('/') ? slug[(slug.LastIndexOf('/') + 1)..] : slug;

        var path = BuildsPageScraper.PagePath(slug, skill.Name);

        var html = await TryReadPageAsync(path, skill, cancellationToken).ConfigureAwait(false);
        if (html.Length > 0)
        {
            // what a page that rendered actually contains, counted rather than described: a page with
            // characters on it and no notables is a different problem from a page that never loaded,
            // and both look like "0 notables" unless the read says which it was
            _client.Log?.Invoke(
                $"ladder notables: {skill.Name} page rendered {html.Length:N0} chars, " +
                $"{CountOf(html, "/character/")} character links, " +
                $"{CountOf(html, "Cluster")} cluster mentions, {CountOf(html, "Notable")} notable mentions");
        }

        // the rail's own panel first: PASSIVES with the Cluster selector is the ranking, printed with
        // the page's own build count beside it. The word scan stays as the fallback for a page whose
        // rail is spelled differently.
        var page = NotablesPageScraper.ReadPassives(html, IsClusterNotable, CanonicalNotable);
        if (page.Rows.Count < PageRowFloor)
        {
            page = NotablesPageScraper.Read(html, IsClusterNotable, CanonicalNotable, skill.BuildCount);
        }

        // one small file per gem, every time: the rail as the page handed it over, the rows this app
        // kept, and the rows it dropped with the reason. A screenshot can be argued with; a list of names
        // beside their own percentages cannot - either it matches the page or the parse is wrong.
        var railPath = _store.SaveDiagnosticText($"rail-{skill.Name}", RailReport(skill.Name, html, page));

        _client.Log?.Invoke(
            $"ladder notables: {skill.Name} page: {page.Rows.Count} notables, " +
            $"bench {page.Bench}, {page.ClusterLinks.Count} cluster links; " +
            (railPath.Length > 0 ? $"the rail as read is in {railPath}" : "the rail could not be saved"));
        Debug.WriteLine("[forever-exiled] ladder notables page report");
        Debug.WriteLine(page.Report);

        var characters = NotablesPageScraper.CharacterLinks(html);

        if (page.Rows.Count >= PageRowFloor)
        {
            return new PageResult(page, characters);
        }

        // the table may only be rendered once a size is picked, and the page's own links say how that
        // is spelled: reading them beats guessing a query parameter from here
        foreach (var link in page.ClusterLinks.Take(2))
        {
            // not `path`: the page this method already fetched is called that, and C# refuses a nested
            // declaration of a name the enclosing scope holds (CS0136)
            var linkPath = link.StartsWith("/", StringComparison.Ordinal) ? link[1..] : link;
            if (!linkPath.StartsWith("poe1/", StringComparison.Ordinal)
                || linkPath.Contains("://", StringComparison.Ordinal))
            {
                continue;
            }

            var linked = await TryReadPageAsync(linkPath, skill, cancellationToken).ConfigureAwait(false);
            if (linked.Length == 0)
            {
                continue;
            }

            var retry = NotablesPageScraper.Read(linked, IsClusterNotable, CanonicalNotable, skill.BuildCount);
            Debug.WriteLine($"[forever-exiled] ladder notables page report for {linkPath}");
            Debug.WriteLine(retry.Report);
            if (retry.Rows.Count > page.Rows.Count)
            {
                html = linked;
                page = retry;
            }

            if (page.Rows.Count >= PageRowFloor)
            {
                return new PageResult(page, NotablesPageScraper.CharacterLinks(html));
            }
        }

        // a page we cannot read is the only witness to why: keep it, and say where
        var saved = _store.SaveDiagnosticText($"ladder-notables-{skill.Name}-page", html);

        _client.Log?.Invoke(
            $"ladder notables: {skill.Name} - no notable ranking in the page this app recognises." +
            $"{(saved.Length > 0 ? " Markup saved to " + saved : string.Empty)}" +
            $" {page.Report.Replace(Environment.NewLine, " ")}");
        return new PageResult(page, characters);
    }

    /// <summary>
    /// The passives rail in text: the page's own count, every row the document held with the share printed
    /// beside it, the rows that survived the cluster-notable check, and the ones that did not. Written for
    /// every gem so the numbers on the card can be checked against one file instead of a screenshot.
    /// </summary>
    private static string RailReport(string skillName, string html, NotablesPageScraper.PageRead page)
    {
        var report = new StringBuilder();
        report.AppendLine($"gem: {skillName}");
        report.AppendLine($"page states: {BuildsPageScraper.ReadTotal(html):N0} characters");
        report.AppendLine($"bench read: {page.Bench:N0}");
        report.AppendLine($"notables kept: {page.Rows.Count}");

        var raw = NotablesPageScraper.RailNames(html);
        report.AppendLine($"rows in the passives section: {raw.Count}");
        report.AppendLine();
        report.AppendLine("rows as the page printed them:");
        foreach (var (name, percent) in raw)
        {
            report.AppendLine($"  {name} | {percent}");
        }

        report.AppendLine();
        report.AppendLine("kept as cluster notables, with their share of the bench:");
        foreach (var row in page.Rows)
        {
            var share = page.Bench > 0 ? row.Count * 100.0 / page.Bench : 0;
            report.AppendLine($"  {row.Name} | {share:0.0}% | {row.Count:N0}");
        }

        report.AppendLine();
        report.AppendLine("dropped, because the name is not a cluster notable:");
        foreach (var (name, percent) in raw)
        {
            if (page.Rows.Any(kept => string.Equals(kept.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            report.AppendLine($"  {name} | {percent}");
        }

        return report.ToString();
    }

    /// <summary>One page read: what it yielded, and the builds it links to.</summary>
    private sealed record PageResult(NotablesPageScraper.PageRead Page, IReadOnlyList<string> Characters);

    /// <summary>The first words of a page, on one line, for a log that has no room for a document.</summary>
    private static string Opening(string text)
    {
        var slice = text.Length <= 200 ? text : text[..200];
        var builder = new System.Text.StringBuilder(slice.Length);
        var space = false;
        foreach (var character in slice)
        {
            if (char.IsWhiteSpace(character))
            {
                space = true;
                continue;
            }

            if (space && builder.Length > 0)
            {
                builder.Append(' ');
            }

            space = false;
            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>How many times a literal appears in a page, for a log line that has to be counted.</summary>
    private static int CountOf(string text, string needle)
    {
        if (text.Length == 0 || needle.Length == 0)
        {
            return 0;
        }

        var count = 0;
        var at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            count++;
            at += needle.Length;
        }

        return count;
    }

    private async Task<string> TryReadPageAsync(string path, SkillStat skill, CancellationToken cancellationToken)
    {
        try
        {
            if (PageReader is { IsReady: true } reader)
            {
                var rendered = await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);

                // the browser says nothing about why a page came back empty, and an empty page reads
                // exactly like a parser that found nothing in a full one
                if (rendered.Length == 0)
                {
                    _client.Log?.Invoke($"ladder notables: {skill.Name} page {path} did not render in the browser");
                }

                return rendered;
            }

            return await _client.ReadPageAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (RateLimitedException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException or TimeoutException)
        {
            _client.Log?.Invoke($"ladder notables: {skill.Name} page {path} failed - {ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>The league slug the site puts in its own URLs.</summary>
    private static string LeagueSlug(LeagueInfo league)
    {
        var slug = league.Url.Trim('/');
        return slug.Contains('/') ? slug[(slug.LastIndexOf('/') + 1)..] : slug;
    }

    /// <summary>
    /// The builds page for a league, or for one of its gems. Read by the browser when the app has one,
    /// because the site answers a rendered tab and 403s an HTTP client outright.
    /// </summary>
    private async Task<string> ReadLadderPageAsync(
        LeagueInfo league,
        string? skill,
        CancellationToken cancellationToken,
        bool rails = true,
        int minRows = 0)
    {
        var path = BuildsPageScraper.PagePath(LeagueSlug(league), skill);

        if (PageReader is { IsReady: true } reader)
        {
            var rendered = await reader.ReadAsync(path, cancellationToken, rails, minRows).ConfigureAwait(false);
            if (rendered.Length == 0)
            {
                _client.Log?.Invoke($"ladder page {path} did not render in the browser");
            }
            else
            {
                // what the browser actually handed back, in its own first words: a document that opens
                // with markup is the page, one that opens with a challenge or a shell is not, and the
                // character count alone cannot tell the two apart
                _client.Log?.Invoke($"ladder page {path}: {rendered.Length:N0} chars, opens with: {Opening(rendered)}");
            }

            return rendered;
        }

        _client.Log?.Invoke($"ladder page {path}: no browser attached, asking over HTTP");
        return await _client.ReadPageAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 1 - ladder + popularity + DPS grading.</summary>
    public async Task<SnapshotDocument> RefreshLadderAsync(
        LeagueInfo league,
        AppSettings settings,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(league);
        ArgumentNullException.ThrowIfNull(settings);

        progress?.Report(new SyncProgress("Ladder", "Reading the league page", 0, 1));

        // The page, once, for the whole league: it prints every build it found, the skills those
        // builds run and a page of the ladder itself. The API used to answer this and no longer does -
        // its routes are addressed by a version hash the site stopped publishing, which is why the
        // ladder went quiet with a 404 whose URL had two slashes in it.
        var html = await ReadLadderPageAsync(league, null, cancellationToken).ConfigureAwait(false);
        var rows = BuildsPageScraper.ParseBuilds(html);
        var totalBuilds = BuildsPageScraper.ReadTotal(html);
        var counts = BuildsPageScraper.ReadSkills(html, totalBuilds);
        var ladderWarning = string.Empty;

        if (rows.Count == 0)
        {
            ladderWarning = html.Length == 0
                ? "the league page did not render, so there is no ladder to grade"
                : $"the league page rendered ({html.Length:N0} chars) but carried no ladder rows this app recognises";
            _client.Log?.Invoke(ladderWarning);
        }

        _client.Log?.Invoke(
            $"ladder page: {html.Length:N0} chars, {rows.Count} rows, {totalBuilds:N0} characters, " +
            $"{counts.Count} skills");

        if (totalBuilds <= 0)
        {
            totalBuilds = rows.Count;
        }

        var rowsWithDps = rows.Count(row => row.Dps > 0);
        if (rows.Count > 0 && rowsWithDps == 0)
        {
            ladderWarning = ladderWarning.Length > 0
                ? ladderWarning
                : $"no ladder row carried a DPS value ({rows.Count} rows read), so builds are sampled " +
                  "in the site's order instead of by DPS";
            _client.Log?.Invoke(ladderWarning);
        }

        // one row's own markup beside the rail: a figure that disagrees with the page is a question about
        // that row's cells, and the cells answer it better than another screenshot
        var cells = BuildsPageScraper.RowCells(html);
        var rowSample = _store.SaveDiagnosticText("ladder-first-row", cells);
        _client.Log?.Invoke(
            $"ladder row: {(cells.Length > 600 ? cells[..600] + "…" : cells).Replace(Environment.NewLine, " | ")}");


        _client.Log?.Invoke(
            $"ladder rail: {string.Join(", ", BuildsPageScraper.SkillRailNames(html).Take(24).Select(row =>
                $"{row.Name} {(row.Percent.Length == 0 ? "no figure" : row.Percent + "%")}"))}; " +
            (rowSample.Length > 0 ? $"the first ladder row is in {rowSample}" : "the first row could not be saved"));

        var readable = counts
            .Select(c => new
            {
                c.Name,
                c.Count,
                // as printed, with the count only as a fallback for a row that printed nothing usable
                Share = c.Percent > 0 ? c.Percent : totalBuilds > 0 ? c.Count * 100.0 / totalBuilds : 0,
            })
            // the share is rebuilt from a rounded count, so a gem the page prints at exactly the floor
            // arrives a hair under it; a twentieth of a point absorbs that rounding and nothing else,
            // where half a point also let every gem printed at half the floor through
            .Where(c => c.Share + 0.05 >= settings.MinPopularityPercent && c.Name.Length > 0)
            .OrderByDescending(c => c.Count)
            .ToList();

        // how many the floor actually admitted, before any cap: a list that stops at a round number is
        // the cap talking, and a window that only says "12 skills above 1%" cannot be read any other way
        var aboveFloor = readable.Count;

        var candidates = readable.Take(Math.Max(1, settings.MaxSkills)).Where(c => c.Name.Length > 0).ToList();

        _client.Log?.Invoke(
            $"ladder: {counts.Count} gems on the league page, {aboveFloor} at or above " +
            $"{DpsFormatter.Percent(settings.MinPopularityPercent)} popularity, " +
            $"{candidates.Count} kept (MaxSkills {settings.MaxSkills}); " +
            $"top: {string.Join(", ", candidates.Take(3).Select(c => $"{c.Name} {c.Share:0.0}%"))}");

        if (candidates.Count == 0)
        {
            // what the rail actually printed, in the one place the reader will look for it: a floor that
            // admits nothing is either the reader's setting or a rail this app misread, and the shares
            // themselves are the only thing that tells the two apart
            var printed = string.Join(", ", counts
                .OrderByDescending(c => c.Percent)
                .Take(5)
                .Select(c => $"{c.Name} {c.Percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}%"));

            throw new PoeDataException(
                $"the league page printed no main skills above {DpsFormatter.Percent(settings.MinPopularityPercent)} " +
                $"popularity ({counts.Count} gems on its rail, highest: {printed}), so there is nothing to grade. " +
                "Try another league, lower the floor, or sync again in a minute.");
        }

        var denominator = candidates.Count + 1;
        var skills = new List<SkillStat>(candidates.Count);

        for (var index = 0; index < candidates.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidate = candidates[index];
            progress?.Report(new SyncProgress(
                "Ladder",
                $"Reading {candidate.Name}",
                index + 1,
                denominator));

            var skillRows = rows
                .Where(r => string.Equals(r.MainSkill, candidate.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var buildCount = candidate.Count;
            var notables = new List<LadderNotable>();
            var ladderBuilds = 0;

            // one page per gem, which is where the ladder rows for it live together with the passives
            // rail that ranks its notables. The league page only holds the top builds overall.
            var skillHtml = await ReadLadderPageAsync(league, candidate.Name, cancellationToken)
                .ConfigureAwait(false);

            if (skillHtml.Length > 0)
            {
                var pageRows = BuildsPageScraper.ParseBuilds(skillHtml, candidate.Name);
                if (pageRows.Count > 0)
                {
                    skillRows = pageRows;
                }

                var pageTotal = BuildsPageScraper.ReadTotal(skillHtml);
                if (pageTotal > 0)
                {
                    buildCount = pageTotal;
                }

                var passives = NotablesPageScraper.ReadPassives(skillHtml, IsClusterNotable, CanonicalNotable);
                if (passives.Rows.Count >= PageRowFloor && passives.Bench > 0)
                {
                    notables = passives.Rows.ToList();
                    ladderBuilds = passives.Bench;
                }

                // the names, not just the count: twelve notables means nothing on its own, twelve named
                // notables with their shares can be checked against the rail the reader is looking at
                var named = string.Join(", ", notables.Take(6).Select(row =>
                    $"{row.Name} {(ladderBuilds > 0 ? row.Count * 100.0 / ladderBuilds : 0):0.0}%"));

                _client.Log?.Invoke(
                    $"ladder notables: {candidate.Name} - {notables.Count} cluster notables on its passives " +
                    $"rail, each a share of the {ladderBuilds:N0} builds its page states" +
                    $"{(notables.Count == 0 ? " (no passives rail in the page)" : ": " + named)}");
            }

            foreach (var row in skillRows)
            {
                if (row.MainSkill.Length == 0)
                {
                    row.MainSkill = candidate.Name;
                }
            }

            var graded = skillRows
                .Where(r => r.Dps > 0)
                .OrderByDescending(r => r.Dps)
                .ToList();

            var orderable = graded.Count > 0 ? graded : skillRows;
            var dpsValues = graded.Select(r => r.Dps).ToList();

            // the class rail on a gem's own page is that gem's classes, printed by the site over all of
            // its builds; a page of ladder rows is a hundred of them and reads 47% where the site says 80
            var pageClasses = BuildsPageScraper.ReadClasses(skillHtml);

            // the builds this gem will be sampled from, named with the number that ranked them: the sample
            // is only ever as good as this list, and a list nobody can read is a list nobody can check
            var depth = Math.Clamp(settings.SampleDepth, 1, 200);
            _client.Log?.Invoke(
                $"ladder builds: {candidate.Name} - top {Math.Min(orderable.Count, depth)} of {buildCount:N0} " +
                $"by DPS: " +
                string.Join(", ", orderable.Take(depth).Select(build =>
                    $"{build.Name} {DpsFormatter.Format(build.Dps)}")));

            var stat = new SkillStat
            {
                Name = candidate.Name,
                BuildCount = buildCount,
                PopularityPercent = Math.Round(candidate.Share, 2),
                AverageDps = dpsValues.Count > 0 ? dpsValues.Average() : 0,
                PeakDps = dpsValues.Count > 0 ? dpsValues[0] : 0,
                MedianDps = Median(dpsValues),
                DamageType = DamageTypes.Classify(candidate.Name),
                Classes = ClassShares.From(orderable),
                TopBuilds = orderable.Take(depth).ToList(),
                LadderNotables = notables,
                LadderBuilds = ladderBuilds,
                LadderReadBuilds = 0,
                LadderVersion = notables.Count > 0 ? LivePageVersion : string.Empty,
            };

            if (pageClasses.Count > 0)
            {
                stat.Classes = pageClasses
                    .Select(entry => new ClassShare
                    {
                        Name = entry.Name,
                        Count = (int)Math.Round(entry.Percent / 100.0 * buildCount),
                        Percent = entry.Percent,
                    })
                    .ToList();
            }

            skills.Add(stat);
        }

        BorrowBaseGemDps(skills);

        var missing = skills
            .Where(s => s.TopBuilds.Count == 0)
            .Select(s => s.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (missing.Count > 0 && ladderWarning.Length == 0)
        {
            var examples = string.Join(", ", missing.Take(4)) + (missing.Count > 4 ? ", …" : string.Empty);
            ladderWarning =
                $"{missing.Count} of {candidates.Count} skills came back without builds ({examples}), " +
                "so their DPS is unknown until they answer. Press SYNC again to retry them.";
            _client.Log?.Invoke(ladderWarning);
        }

        // rows on disk but no skill owns them: the row's own skill could not be resolved, so every
        // build is invisible to the lab even though the page answered
        if (ladderWarning.Length == 0 && rows.Count > 0 && skills.All(s => s.TopBuilds.Count == 0))
        {
            var unattributed = rows.Count(r => r.MainSkill.Length == 0);
            ladderWarning =
                $"Read {rows.Count} ladder rows but could not attribute them to a skill " +
                $"({unattributed} had no resolvable main skill), so there are no builds to sample.";
            _client.Log?.Invoke(ladderWarning);
        }

        var previous = _store.LoadSnapshot(league.Url);

        var document = new SnapshotDocument
        {
            LeagueUrl = league.Url,
            LeagueName = league.Name,
            SnapshotName = league.SnapshotName,
            SnapshotVersion = league.Version,
            Source = SnapshotDocument.SourceLive,
            GeneratedAt = DateTimeOffset.UtcNow,
            MinPopularityPercent = settings.MinPopularityPercent,
            TotalBuildsInLeague = totalBuilds,
            LadderWarning = ladderWarning,
            LadderDpsMissing = rows.Count > 0 && rowsWithDps == 0,
            LadderRowCount = rows.Count,
            LadderDpsRows = rowsWithDps,
            LadderResponseSummary =
                $"page: {html.Length:N0} chars, {rows.Count} rows, {totalBuilds:N0} characters, " +
                $"{counts.Count} skills",
            // the rail is a popularity ranking: a gem listed last because its best build is slower is
            // a gem the reader cannot find, whatever the column beside it says
            Skills = skills
                .OrderByDescending(s => s.PopularityPercent)
                .ThenByDescending(s => s.BuildCount)
                .ThenByDescending(s => s.PeakDps)
                .ToList(),
            Characters = previous?.Characters ?? new List<CharacterSnapshot>(),
        };

        _store.SaveSnapshot(document);

        progress?.Report(new SyncProgress("Ladder", "Ladder ready", denominator, denominator));
        return document;
    }

    /// <summary>
    /// The next builds to read for a skill: its top builds in DPS order, minus the ones already
    /// sampled, capped at <paramref name="depth"/>.
    ///
    /// Dropping the sampled builds *before* taking depth is the whole point. Taking the top
    /// depth first meant every later call looked at the same handful, found them sampled, and
    /// reported "already sampled" while the rest of that skill's builds had never been visited -
    /// which is how a hero card could read "21 of 40" while the app claimed everything was done.
    /// </summary>
    public static List<BuildRef> NextSampleTargets(IEnumerable<BuildRef> topBuilds, ISet<string> sampled, int depth)
    {
        ArgumentNullException.ThrowIfNull(topBuilds);
        ArgumentNullException.ThrowIfNull(sampled);

        return topBuilds
            .Where(build => build.Name.Length > 0)
            .OrderByDescending(build => build.Dps)
            .Where(build => !sampled.Contains($"{build.Account}/{build.Name}"))
            .Take(Math.Max(1, depth))
            .ToList();
    }

    /// <summary>
    /// Phase 2 - samples the top-DPS builds of one skill and extracts cluster jewels.
    /// </summary>
    public async Task<SnapshotDocument> SampleSkillAsync(
        SnapshotDocument document,
        string skillName,
        int depth,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default,
        ISet<string>? openedThisRun = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        LastSamplingError = string.Empty;

        var skill = document.Skills.FirstOrDefault(s =>
            string.Equals(s.Name, skillName, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
        {
            return document;
        }

        // what this run has already opened, not what the snapshot already holds: a build a previous pass
        // read is still one of this gem's top builds, and skipping it is what walked this gem's sample
        // into the tail of its page (see NextTargetsAsync)
        var opened = openedThisRun ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var targets = await NextTargetsAsync(skill, ToLeague(document), opened, depth, cancellationToken)
            .ConfigureAwait(false);

        if (targets.Count == 0)
        {
            progress?.Report(new SyncProgress("Sampling", $"{skillName} is already sampled", 1, 1));
            return document;
        }

        var sinceSave = 0;
        var completed = 0;
        var added = 0;
        var failedInARow = 0;

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new SyncProgress(
                "Sampling",
                $"{skillName}: {target.Name}",
                completed,
                targets.Count));

            // a build two gems both name is one character: the second gem counts it and does not open its
            // page again
            opened.Add($"{target.Account}/{target.Name}");

            try
            {
                var character = await _client.GetCharacterAsync(ToLeague(document), target, cancellationToken).ConfigureAwait(false);
                character.MainSkill = skillName;
                character.League = document.LeagueName;
                if (character.Dps <= 0)
                {
                    character.Dps = target.Dps;
                }

                if (character.ClassName.Length == 0)
                {
                    character.ClassName = target.ClassName;
                }

                if (character.Level == 0)
                {
                    character.Level = target.Level;
                }

                // and the build is on the skill's tracking list, because it came off that skill's own
                // page - the cards scope their sample to those builds, and a build read from the page
                // but absent from the list is a sample the panel then refuses to count
                if (!skill.TopBuilds.Any(build =>
                        string.Equals($"{build.Account}/{build.Name}", $"{target.Account}/{target.Name}", StringComparison.OrdinalIgnoreCase)))
                {
                    skill.TopBuilds.Add(target);
                }

                document.Characters.RemoveAll(c =>
                    string.Equals(c.Key, character.Key, StringComparison.OrdinalIgnoreCase));
                document.Characters.Add(character);

                if (++sinceSave >= 3)
                {
                    _store.SaveSnapshot(document);
                    sinceSave = 0;
                }

                added++;
                failedInARow = 0;
            }
            catch (RateLimitedException)
            {
                // not this character's fault, and retrying the next one cannot help
                throw;
            }
            catch (PoeDataException ex)
            {
                _client.Log?.Invoke($"character {target.Name}: {ex.Message}");

                // a build that cannot be read is skipped, not fatal: stopping on the third one is how a
                // run of twelve builds ended at a quarter of its bar and moved to the next gem with
                // nothing said about the nine it never tried
                failedInARow++;
                if (failedInARow == 3)
                {
                    _client.Log?.Invoke(
                        $"{skillName}: {failedInARow} builds in a row could not be read; carrying on with the rest");
                }
            }

            completed++;
        }

        document.GeneratedAt = DateTimeOffset.UtcNow;
        _store.SaveSnapshot(document);

        progress?.Report(new SyncProgress("Sampling", $"{skillName} sampled", targets.Count, targets.Count));
        return document;
    }

    /// <summary>
    /// The Watcher's Eyes census: for every tracked gem, open the top-DPS builds of its own ladder
    /// page and read the modifiers on the jewels they wear.
    ///
    /// The shape is the cluster screen's, because the site makes it so: one page per gem names the
    /// builds, one page per build carries the items, and the items are only legible in their hover
    /// tooltips. What differs is the depth - twenty builds per gem, from the gem's own page, not the
    /// top of the league table - and what is kept: a Watcher's Eye's aura modifiers instead of a
    /// cluster jewel's notables.
    ///
    /// Pages already read for their tooltips are not opened again: a character's answer does not
    /// change between two presses of the button, and a census that re-walks every page each time is
    /// a census nobody can afford to run twice.
    /// </summary>
    public async Task<SnapshotDocument> SampleWatchersEyesAsync(
        SnapshotDocument document,
        int depth,
        double minPopularityPercent = 0,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        LastSamplingError = string.Empty;
        LastEyePagesRead = 0;

        var league = ToLeague(document);
        var perGem = Math.Clamp(depth, 1, 100);
        // the gems are the ones at the popularity floor *now*: the setting is the user's, and a
        // snapshot cut while the floor was lower must not smuggle its extra gems into this pass
        var skills = document.Skills
            .Where(skill => skill.PopularityPercent + 0.05 >= minPopularityPercent)
            .ToList();

        if (skills.Count == 0)
        {
            skills = document.Skills.ToList();
        }

        var total = Math.Max(1, skills.Count * perGem);

        LastEyePagesAsked = total;
        LastEyeGemsUnread = 0;
        LastEyeCensusNote = string.Empty;

        var read = 0;
        var unreadGems = 0;
        var cached = 0;
        var wearers = 0;
        var jewels = 0;
        var done = 0;
        var sinceSave = 0;
        var unreadable = 0;

        // the pass is timed, because "an hour" is a fact about this loop and the log has to be able to
        // contradict it or own it
        var clock = Stopwatch.StartNew();

        for (var index = 0; index < skills.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var skill = skills[index];
            progress?.Report(new SyncProgress(
                "Watcher's Eyes",
                $"Reading {skill.Name}'s top {perGem} builds",
                index * perGem,
                total));

            var gemClock = Stopwatch.StartNew();
            var (targets, fromPage) = await ReadTopRefsAsync(skill, league, perGem, cancellationToken)
                .ConfigureAwait(false);

            // the gem's own page - the one that says which twenty builds are its top twenty - gave
            // nothing. Falling back to the builds a previous sync happened to hold is how a census of
            // thirty pages answered "none of these builds wears one": those are not the gem's top
            // twenty, they are whatever was left over, and the screen then printed a conclusion that
            // the run had no right to make.
            if (!fromPage)
            {
                unreadGems++;
                _client.Log?.Invoke(
                    $"watcher's eyes: {skill.Name} - its ladder page gave no rows and no links, so the gem " +
                    "is left unread rather than sampled from stale rows");
                done += perGem;
                continue;
            }

            if (targets.Count == 0)
            {
                _client.Log?.Invoke($"watcher's eyes: {skill.Name} - the page named no builds");
                done += perGem;
                continue;
            }

            var gemRead = 0;
            var gemWearers = 0;

            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(new SyncProgress("Watcher's Eyes", $"{skill.Name}: {target.Name}", done, total));

                var key = $"{target.Account}/{target.Name}";
                var existing = document.Characters.FirstOrDefault(c =>
                    string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

                if (existing is { WatcherEyesRead: true } answered
                    && answered.EyeWalkVersion >= CharacterPageScraper.EyeWalkVersion)
                {
                    // already answered by the walk this build reads with. A character whose walk was an
                    // older one is re-opened: its empty eye list is a selector that missed the tile, not a
                    // build that wears none, and trusting it is how a census of a hundred pages finds
                    // nothing at all
                    cached++;
                    gemRead++;
                    MarkSampled(existing, skill.Name);
                    if (existing.HasWatcherEye)
                    {
                        gemWearers++;
                    }


                    done++;
                    continue;
                }

                try
                {
                    // eyesOnly: this pass is the census, and its log is read on the eye tab - the cluster
                    // jewels on the same page are somebody else's question and are not narrated here
                    var character = await _client.GetCharacterAsync(league, target, cancellationToken, eyesOnly: true)
                        .ConfigureAwait(false);

                    if (character.MainSkill.Length == 0)
                    {
                        character.MainSkill = skill.Name;
                    }

                    character.League = document.LeagueName;
                    if (character.Dps <= 0)
                    {
                        character.Dps = target.Dps;
                    }

                    if (character.ClassName.Length == 0)
                    {
                        character.ClassName = target.ClassName;
                    }

                    if (character.Level == 0)
                    {
                        character.Level = target.Level;
                    }

                    // re-read characters replace the stale row rather than sitting beside it: the same
                    // build twice is a character counted twice in every share on the screen - but the
                    // gems it was sampled for travel with it, or a second gem's coverage row loses it
                    if (existing is not null)
                    {
                        character.SampledFor.AddRange(existing.SampledFor);
                        document.Characters.Remove(existing);
                    }

                    MarkSampled(character, skill.Name);
                    document.Characters.Add(character);

                    read++;
                    gemRead++;
                    unreadable = 0;
                    LastEyePagesRead++;
                    jewels += character.WatcherEyes.Count;

                    if (character.HasWatcherEye)
                    {
                        wearers++;
                        gemWearers++;
                    }

                    if (++sinceSave >= 3)
                    {
                        _store.SaveSnapshot(document);
                        sinceSave = 0;
                    }
                }
                catch (RateLimitedException)
                {
                    throw;
                }
                catch (PoeDataException ex)
                {
                    // a browser that cannot read a page will not read the next four hundred either: three
                    // in a row with nothing read is a census that should say so, not a twenty-minute wait
                    if (++unreadable >= 3 && read == 0)
                    {
                        _client.Log?.Invoke(
                            $"watcher's eyes: the first {unreadable} pages could not be read - stopping. " +
                            $"The browser lines above say why ({ex.Message})");

                        LastEyeGemsUnread = skills.Count;
                        LastEyeCensusNote =
                            $"asked {total} pages over {skills.Count} gems - not one of the first pages " +
                            "could be read, so this run answers nothing";

                        document.GeneratedAt = DateTimeOffset.UtcNow;
                        _store.SaveSnapshot(document);
                        return document;
                    }

                    _client.Log?.Invoke($"watcher's eyes: {skill.Name} - {target.Name}: {ex.Message}");
                }

                done++;
            }

            _client.Log?.Invoke(
                $"watcher's eyes: {skill.Name} - {gemRead} of {targets.Count} top builds read, " +
                $"{gemWearers} wearing one, {gemClock.Elapsed.TotalSeconds:0.0}s for this gem");
        }

        document.GeneratedAt = DateTimeOffset.UtcNow;
        _store.SaveSnapshot(document);

        var perPage = read > 0 ? clock.Elapsed.TotalSeconds / read : 0;
        _client.Log?.Invoke(
            $"watcher's eyes: {skills.Count} gems, {read} pages opened, {cached} builds already read, " +
            $"{wearers} wearing one, {jewels} jewels; {clock.Elapsed.TotalMinutes:0.0} min in total, " +
            $"{perPage:0.0}s a page; the pass is saved in the snapshot");

        LastEyeGemsUnread = unreadGems;
        LastEyeCensusNote = unreadGems > 0 || read < total
            ? $"asked {total} pages over {skills.Count} gems - {read} read, {unreadGems} gem" +
              (unreadGems == 1 ? string.Empty : "s") + " whose ladder page never rendered"
            : string.Empty;

        if (LastEyeCensusNote.Length > 0)
        {
            _client.Log?.Invoke($"watcher's eyes: {LastEyeCensusNote}");
        }

        progress?.Report(new SyncProgress("Watcher's Eyes", "Census finished", total, total));
        return document;
    }

    /// <summary>
    /// Records that this character was drawn from this gem's page. It is a list because a build can be
    /// in the top twenty of several gems and is still one character: the coverage strip is per gem and
    /// the sample is per character, and one field cannot be both.
    /// </summary>
    private static void MarkSampled(CharacterSnapshot character, string skill)
    {
        if (!character.SampledFor.Contains(skill, StringComparer.OrdinalIgnoreCase))
        {
            character.SampledFor.Add(skill);
        }
    }

    /// <summary>
    /// A gem's top builds as its own ladder page prints them, by the page's DPS column, with the
    /// character hrefs the site wrote beside each row.
    ///
    /// It is <see cref="NextTargetsAsync"/> without the "already sampled" filter: the census wants the
    /// same twenty builds on every run, including the ones a cluster pass has already opened, because
    /// its shares are measured against exactly those twenty.
    ///
    /// Two sources, in that order: the page's ranked rows, which carry the DPS column, and then the
    /// character links it printed, which do not. A page that renders thirteen rows and links twenty
    /// builds is a page with twenty builds on it - asking it for twenty and accepting thirteen is how a
    /// "top twenty" screen came to print thirteen.
    /// </summary>
    private async Task<(List<BuildRef> Targets, bool FromPage)> ReadTopRefsAsync(
        SkillStat skill,
        LeagueInfo league,
        int depth,
        CancellationToken cancellationToken)
    {
        var wanted = Math.Max(1, depth);
        // minRows: this gem's own twenty builds have to be on the page before it is read. The table
        // fills after the navigation, and a read that stopped at its first two rows is a census of two
        // +1 because a table's first <tr> is its header: nineteen builds and a header is a page read one
        // build short
        var html = await ReadLadderPageAsync(league, skill.Name, cancellationToken, rails: false, minRows: wanted + 1)
            .ConfigureAwait(false);

        var rows = BuildsPageScraper.ParseBuilds(html, skill.Name)
            .Where(build => build.Name.Length > 0)
            .OrderByDescending(build => build.Dps)
            .ToList();

        var links = BuildsPageScraper.ReadCharacterRefs(html)
            .Where(build => build.Name.Length > 0)
            .ToList();

        var refs = rows.ToList();

        var paths = links
            .GroupBy(build => $"{build.Account}/{build.Name}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().PagePath, StringComparer.OrdinalIgnoreCase);

        foreach (var build in refs)
        {
            if (build.PagePath.Length == 0 && paths.TryGetValue($"{build.Account}/{build.Name}", out var path))
            {
                build.PagePath = path;
            }
        }

        // A read can land while the site is still sorting its table, and what comes back is the page in
        // the site's default order: a hundred builds whose best DPS sits below this gem's own twentieth.
        // Its top twenty by DPS would then be twenty builds that are not the gem's top twenty - the
        // census of the wrong characters. The gem's tracked list is the ranking the screen showed, so
        // when the page disagrees with it to that degree the page is not used at all.
        if (refs.Count > 0 && skill.TopBuilds.Count > 0)
        {
            var pageBest = refs.Max(build => build.Dps);
            var trackedWorst = skill.TopBuilds
                .Where(build => build.Dps > 0)
                .Select(build => build.Dps)
                .DefaultIfEmpty(0)
                .Min();

            if (trackedWorst > 0 && pageBest > 0 && pageBest < trackedWorst)
            {
                var tracked = skill.TopBuilds
                    .Where(build => build.Name.Length > 0)
                    .OrderByDescending(build => build.Dps)
                    .Take(wanted)
                    .ToList();

                _client.Log?.Invoke(
                    $"watcher's eyes: {skill.Name} - its page came back in a different order (the best " +
                    $"build on it reads {DpsFormatter.Format(pageBest)} where the gem's own list ends at " +
                    $"{DpsFormatter.Format(trackedWorst)}), so the gem's {tracked.Count} tracked builds are " +
                    "census'd instead of the page's rows");

                return (tracked, true);
            }
        }

        // what the snapshot already knows about these builds travels with them: a row read off a page
        // carries no class of its own, and the class is what the card prints under the name
        var known = skill.TopBuilds
            .GroupBy(build => $"{build.Account}/{build.Name}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        void Adopt(BuildRef build)
        {
            if (!known.TryGetValue($"{build.Account}/{build.Name}", out var row))
            {
                return;
            }

            if (build.Dps <= 0)
            {
                build.Dps = row.Dps;
            }

            if (build.ClassName.Length == 0)
            {
                build.ClassName = row.ClassName;
            }

            if (build.Level <= 0)
            {
                build.Level = row.Level;
            }

            if (build.PagePath.Length == 0)
            {
                build.PagePath = row.PagePath;
            }
        }

        foreach (var build in refs)
        {
            Adopt(build);
        }

        // the links the rows did not account for: same page, same builds, written without the numbers
        if (refs.Count < wanted)
        {
            var seen = new HashSet<string>(
                refs.Select(build => $"{build.Account}/{build.Name}"),
                StringComparer.OrdinalIgnoreCase);

            foreach (var link in links)
            {
                if (!seen.Add($"{link.Account}/{link.Name}"))
                {
                    continue;
                }

                Adopt(link);
                refs.Add(link);

                if (refs.Count >= wanted)
                {
                    break;
                }
            }
        }

        var fromPage = refs.Count > 0;

        if (!fromPage)
        {
            // nothing to substitute. The builds a previous sync holds for this gem are not its top
            // twenty - a page that did not render is a fact about the read, and sampling around it is
            // how "none of thirty builds wears one" got printed about a gem nobody had looked at
            _client.Log?.Invoke(
                $"watcher's eyes: {skill.Name} - its page carried no rows and no links " +
                $"({html.Length:N0} chars, opens with: {Opening(html)})");

            return (new List<BuildRef>(), false);
        }

        var targets = refs
            .OrderByDescending(build => build.Dps)
            .Take(wanted)
            .ToList();

        _client.Log?.Invoke(
            $"watcher's eyes: {skill.Name} - page rows {rows.Count}, links {links.Count}, " +
            $"page builds {refs.Count}, opening {targets.Count} of the {wanted} asked for" +
            (targets.Count < wanted
                ? $" - the page itself carries only {refs.Count}, so the gem is read short"
                : string.Empty));

        return (targets, true);
    }

    /// <summary>
    /// The builds a gem's pass opens: its own tracked ranking first, in that order, topped up from the
    /// page's rows only while the list is shorter than the depth asked for. The other way round - page
    /// rows replacing the list - is how a gem whose top twenty had been read opened builds ranked
    /// twenty-nine to forty-eight instead.
    /// </summary>
    public static List<BuildRef> MergeTargets(
        IReadOnlyList<BuildRef> tracked,
        IReadOnlyList<BuildRef> page,
        int depth)
    {
        var wanted = Math.Max(1, depth);
        var chosen = new List<BuildRef>(wanted);

        void Take(BuildRef build)
        {
            if (chosen.Count >= wanted || build.Name.Length == 0)
            {
                return;
            }

            var key = $"{build.Account}/{build.Name}";
            if (chosen.Any(seen => string.Equals($"{seen.Account}/{seen.Name}", key, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            chosen.Add(build);
        }

        foreach (var build in tracked)
        {
            Take(build);
        }

        foreach (var build in page)
        {
            Take(build);
        }

        return chosen;
    }

    /// <summary>
    /// The builds to open for one gem: the gem's own tracked top builds - the list the ladder screen
    /// prints, which is that page's ranking - topped up from the page when the list is shorter than the
    /// depth asked for. Falls back to the rows the sync already holds when the page links to nobody.
    ///
    /// It used to be the page's rows minus every character the snapshot already held, across every gem
    /// and every earlier pass, which is how a gem whose top twenty had been read once opened builds
    /// ranked twenty-nine to forty-eight on the next run: Ethereal Knives of the Massacre's own page
    /// named 173M, 162M, 155M down to 56M and the sample opened 43M, 42M, 41M. Ranked by nothing the
    /// screen shows. The page's rows now only *top up* the tracked list, never replace it, and the
    /// sample of a gem never grows past the depth its ladder list was cut at.
    /// </summary>
    private async Task<List<BuildRef>> NextTargetsAsync(
        SkillStat skill,
        LeagueInfo league,
        ISet<string> opened,
        int depth,
        CancellationToken cancellationToken)
    {
        var html = await ReadLadderPageAsync(league, skill.Name, cancellationToken).ConfigureAwait(false);

        var known = skill.TopBuilds
            .GroupBy(build => $"{build.Account}/{build.Name}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        // The page just read, and nothing older - but by the DPS column, never by the order the rows sit
        // in. The table's first row is not its fastest: a character the reader added to the ladder is
        // pinned above the ranking, so opening rows in document order opens that one first, which is
        // exactly the build that is not on the list the reader is looking at.
        var refs = BuildsPageScraper.ParseBuilds(html, skill.Name)
            .OrderByDescending(build => build.Dps)
            .ToList();

        // the links carry the page address the site actually serves, which the row's own text cannot be
        // rebuilt into; they are matched by account and name, and the ranked rows are what gets sampled
        var paths = BuildsPageScraper.ReadCharacterRefs(html)
            .GroupBy(build => $"{build.Account}/{build.Name}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().PagePath, StringComparer.OrdinalIgnoreCase);

        foreach (var build in refs)
        {
            if (build.PagePath.Length == 0 && paths.TryGetValue($"{build.Account}/{build.Name}", out var path))
            {
                build.PagePath = path;
            }
        }

        if (refs.Count == 0)
        {
            refs = BuildsPageScraper.ReadCharacterRefs(html);
        }

        if (refs.Count == 0)
        {
            _client.Log?.Invoke(
                $"sampling {skill.Name}: neither links nor rows came back from its page " +
                $"({html.Length:N0} chars, {CountOf(html, "/character/")} character links) - " +
                "using the builds the snapshot already holds");
            return NextSampleTargets(skill.TopBuilds, opened, depth);
        }

        // the gem's own list first, in its own ranking: these are the builds the ladder screen named
        var depthAsked = Math.Max(1, depth);
        var tracked = skill.TopBuilds
            .Where(build => build.Name.Length > 0)
            .OrderByDescending(build => build.Dps)
            .Take(depthAsked)
            .ToList();

        // the page is read on this pass as well as the last one, and a read that lands while the site is
        // still sorting its table comes back in the site's default order - a hundred builds whose best
        // reading sits below the gem's own twentieth. That is not this gem's ranking, and extending a
        // sample with it is how the builds opened stopped being the builds the page named
        var pageBest = refs.Max(build => build.Dps);
        var trackedWorst = tracked.Where(build => build.Dps > 0).Select(build => build.Dps).DefaultIfEmpty(0).Min();
        var pageDisagrees = trackedWorst > 0 && pageBest > 0 && pageBest < trackedWorst;

        var chosen = MergeTargets(tracked, pageDisagrees ? new List<BuildRef>() : refs, depthAsked);

        // the page prints a DPS column; the rows the sync already parsed carry it, and a build matched to
        // one of them inherits its numbers so the card can say what it sampled rather than only who
        foreach (var build in chosen)
        {
            if (build.PagePath.Length == 0
                && paths.TryGetValue($"{build.Account}/{build.Name}", out var path))
            {
                build.PagePath = path;
            }

            if (known.TryGetValue($"{build.Account}/{build.Name}", out var row))
            {
                build.Dps = row.Dps;
                build.ClassName = row.ClassName;
                build.Level = row.Level;
            }
        }

        var page = chosen
            .Where(build => !opened.Contains($"{build.Account}/{build.Name}"))
            .ToList();

        var alreadyOpen = chosen.Count - page.Count;
        _client.Log?.Invoke(
            $"sampling {skill.Name}: page rows {refs.Count} (best {DpsFormatter.Format(pageBest)}), the " +
            $"gem's own list {tracked.Count} by DPS, {alreadyOpen} already opened this run, " +
            $"{page.Count} to open; first " +
            $"{string.Join(", ", page.Take(3).Select(build => $"{build.Name} ({DpsFormatter.Format(build.Dps)})"))}; " +
            $"{refs.Count(build => build.Dps <= 0)} of {refs.Count} rows carried no DPS reading, so the " +
            $"rank is short by them; page states {BuildsPageScraper.ReadTotal(html):N0} characters");

        if (pageDisagrees)
        {
            _client.Log?.Invoke(
                $"sampling {skill.Name}: its page came back in a different order - the best build it " +
                $"shows reads {DpsFormatter.Format(pageBest)} where the gem's own list ends at " +
                $"{DpsFormatter.Format(trackedWorst)}, so the page is not the ranking this gem is tracked " +
                "by and it is not used to top the list up");
        }

        return page;
    }

    /// <summary>Samples several skills in sequence (used by "analyse everything").</summary>
    public async Task<SnapshotDocument> SampleManyAsync(
        SnapshotDocument document,
        IEnumerable<string> skillNames,
        int depth,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var skills = skillNames.ToList();
        var opened = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < skills.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // the bar is the whole run, not the gem in front of it: a per-gem count restarts at zero
            // eleven times, which reads as a crawl that never gets past its first gem
            var inner = new Progress<SyncProgress>(tick => progress?.Report(
                new SyncProgress(
                    "Sampling",
                    $"[{i + 1}/{skills.Count}] {tick.Message}",
                    (i * Math.Max(1, depth)) + tick.Completed,
                    skills.Count * Math.Max(1, depth))));

            try
            {
                document = await SampleSkillAsync(document, skills[i], depth, inner, cancellationToken, opened)
                    .ConfigureAwait(false);
            }
            catch (RateLimitedException ex)
            {
                // everything sampled so far is on disk; stopping here is what keeps the next
                // run from earning a longer penalty on requests that cannot succeed
                _store.SaveSnapshot(document);
                LastSamplingError =
                    $"{ex.Message} {i} of {skills.Count} skills were sampled this run, " +
                    $"{document.Characters.Count} characters read in total; the rest continues next time.";
                progress?.Report(new SyncProgress(
                    "Sampling",
                    $"paused by poe.ninja: {document.Characters.Count} characters saved",
                    i,
                    skills.Count));
                break;
            }
        }

        return document;
    }

    private static LeagueInfo ToLeague(SnapshotDocument document) => new()
    {
        Url = document.LeagueUrl,
        Name = document.LeagueName,
        SnapshotName = document.SnapshotName.Length > 0 ? document.SnapshotName : document.LeagueUrl,
        Version = document.SnapshotVersion,
        Type = "exp",
    };


    /// <summary>
    /// poe.ninja publishes no DPS of its own for some Vaal variants - the damage belongs to the
    /// gem it is socketed beside - so their column is zero. Borrowing the base gem's figures is
    /// what the site is effectively showing, provided the UI says where they came from.
    /// </summary>
    private static void BorrowBaseGemDps(List<SkillStat> skills)
    {
        if (skills.Count == 0)
        {
            return;
        }

        var byName = skills.ToDictionary(skill => skill.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var skill in skills.Where(skill => skill.PeakDps <= 0))
        {
            var baseName = BaseGemName(skill.Name);
            if (baseName is null ||
                !byName.TryGetValue(baseName, out var source) ||
                source.PeakDps <= 0)
            {
                continue;
            }

            skill.AverageDps = source.AverageDps;
            skill.PeakDps = source.PeakDps;
            skill.MedianDps = source.MedianDps;
            skill.DpsFromSkill = source.Name;
        }
    }

    /// <summary>"Vaal Reap" measures as "Reap"; anything else has no base gem to borrow from.</summary>
    private static string? BaseGemName(string name)
    {
        const string prefix = "Vaal ";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length
            ? name[prefix.Length..]
            : null;
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 0
            ? (sorted[middle - 1] + sorted[middle]) / 2
            : sorted[middle];
    }
}
