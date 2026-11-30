using System.Diagnostics;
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

    /// <summary>
    /// The catalogue answers with leagues and no versions, which is the shape the probe exists for -
    /// but it answers that way for every gem, and the probe costs six requests. One round is the
    /// diagnosis; the rest would be a rate limit.
    /// </summary>
    private bool _buildEndpointsProbed;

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
    /// Why the last <see cref="SampleSkillAsync"/> pass stopped early, if it did. Empty when
    /// the pass either finished or had nothing to do.
    /// </summary>
    public string LastSamplingError { get; private set; } = string.Empty;

    public SnapshotStore Store => _store;

    public Task<IndexState> GetLeaguesAsync(CancellationToken cancellationToken) =>
        _client.GetIndexStateAsync(cancellationToken);

    /// <summary>
    /// Reads poe.ninja's own per-notable counts for one skill and stores them on the snapshot.
    ///
    /// A snapshot written before the crawler read them - or one synced in quick mode, which groups a
    /// single ladder page and never asks per skill - has none, and the whole-gem card would fall back
    /// to the sample it happens to hold. The numbers are one search away: the same request the grading
    /// pass makes, on the same pacer, filtered to this gem. It says nothing when the skill already has
    /// them, so calling it on every pick costs one lookup and no request.
    ///
    /// The request is pinned to the snapshot's own version when it has one, so the census describes the
    /// same ladder as the rail beside it rather than today's, and falls back to the league's current
    /// version only when that one has rotated out from under a stale snapshot.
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

        // The page first. It carries no version, so it cannot go stale, and it is the same table the
        // reader sees when they pick a cluster size on the site - the API is what 404s the moment the
        // version a snapshot was written against is retired, and that is every snapshot by the next day.
        var page = await ReadPageNotablesAsync(skill, league, cancellationToken).ConfigureAwait(false);
        if (page.Rows.Count >= 3)
        {
            var bench = page.Bench > 0 ? page.Bench : skill.BuildCount;
            skill.LadderNotables = page.Rows.ToList();
            skill.LadderBuilds = bench > 0 ? bench : page.Rows.Sum(row => row.Count);
            skill.LadderVersion = LivePageVersion;
            _client.Log?.Invoke(
                $"ladder notables: {skill.Name} page gives {page.Rows.Count} notables over " +
                $"{skill.LadderBuilds} builds");
            _store.SaveSnapshot(document);
            return true;
        }

        var pinned = PinnedToSnapshot(document, league);
        _client.Log?.Invoke($"ladder notables: asking for {skill.Name} on {pinned.Version}");

        var response = await ReadNotablesResponseAsync(skill, pinned, cancellationToken).ConfigureAwait(false);

        // poe.ninja retires the version a snapshot was written against, and faster than the snapshot
        // itself rotates, so a 404 on the one hash the app was told about says nothing about the data.
        // The catalogue is the only thing that knows today's hashes: read it and give each one a turn
        // instead of betting the card on a single guess.
        if (response is null || response.Index.Total == 0)
        {
            // a plain list: List<string> has no comparer constructor, and string equality is ordinal
            // by default anyway, which is what a poe.ninja hash wants
            var tried = new List<string> { pinned.Version };
            var catalogue = await CatalogueLeaguesAsync(league, cancellationToken).ConfigureAwait(false);
            if (catalogue.All(candidate => candidate.Version.Length == 0))
            {
                // the catalogue publishes leagues but no versions at all any more, so there is no hash
                // to try: ask which build endpoints still answer, once, and put it in the log. A
                // catalogue that is merely empty is the same problem seen earlier, so it probes too.
                await ProbeBuildEndpointsAsync(skill, league, cancellationToken).ConfigureAwait(false);
            }

            foreach (var candidate in catalogue)
            {
                if (candidate.Version.Length == 0 || tried.Contains(candidate.Version))
                {
                    continue;
                }

                if (tried.Count >= 4)
                {
                    break;
                }

                tried.Add(candidate.Version);
                _client.Log?.Invoke(
                    $"ladder notables: {skill.Name} on {pinned.Version} gave nothing, trying " +
                    $"{candidate.Name} on {candidate.Version}");
                response = await ReadNotablesResponseAsync(skill, candidate, cancellationToken).ConfigureAwait(false);
                if (response is not null && response.Index.Total > 0)
                {
                    pinned = candidate;
                    break;
                }
            }
        }

        if (response is null)
        {
            // a dead route and a rejected filter both arrive as "no answer" and need different
            // repairs, so ask the same version for the whole ladder with no filter at all - which is
            // what the grading pass does - and let the log say which of the two is wrong
            var probe = await ReadNotablesResponseAsync(skill, pinned, cancellationToken, filtered: false)
                .ConfigureAwait(false);
            _client.Log?.Invoke(probe is null
                ? "ladder notables: the unfiltered ladder query fails the same way, so the builds route " +
                  "or the version is gone rather than the skills filter"
                : $"ladder notables: the unfiltered ladder answers {probe.Index.Total} builds, so the " +
                  "version is live and the skills filter is what fails");
            return false;
        }

        var index = LadderNotables.Read(response.Index, response.Dictionaries, IsClusterNotable);

        // written on every ask, not only on the failures: "no file at all" and "a file that says the
        // site sent nothing" are different bugs, and the panel looks the same either way
        var report = new System.Text.StringBuilder();
        report.AppendLine($"skill: {skill.Name}");
        report.AppendLine($"version: {pinned.Version} (snapshot: {document.SnapshotVersion})");
        report.AppendLine($"total builds: {response.Index.Total}");
        report.AppendLine(index.Report);
        report.AppendLine(index.HasRows
            ? $"result: bucket \"{index.DimensionId}\" gave {index.Matched} notables, stored over {response.Index.Total} builds"
            : "result: nothing in this response was recognised as cluster notables");
        var text = _store.SaveDiagnosticText($"ladder-notables-{skill.Name}", report.ToString());

        // the whole thing, not the path to it: the debugger's output is where this gets read, and a
        // bucket list is exactly what a status strip has no room for
        Debug.WriteLine("[forever-exiled] ladder notables report");
        Debug.WriteLine(report.ToString());

        if (!index.HasRows)
        {
            var raw = _store.SaveDiagnostic($"ladder-notables-{skill.Name}", response.Raw);
            _client.Log?.Invoke(
                $"ladder notables: {skill.Name} - nothing in the response was recognised as cluster " +
                $"notables. Report: {(text.Length > 0 ? text : "(not written)")}" +
                $"{(raw.Length > 0 ? " · payload: " + raw : string.Empty)}");
            return false;
        }

        skill.LadderNotables = index.Rows.ToList();
        skill.LadderBuilds = response.Index.Total > 0 ? response.Index.Total : skill.BuildCount;
        skill.LadderVersion = pinned.Version;
        _client.Log?.Invoke(
            $"ladder notables: \"{index.DimensionId}\" gives {skill.Name} {index.Matched} notables over " +
            $"{skill.LadderBuilds} builds - {(text.Length > 0 ? text : "report not written")}");
        _store.SaveSnapshot(document);
        return true;
    }

    /// <summary>
    /// Every league poe.ninja advertises today, the one on screen first. The census is a skill's, and a
    /// skill's notables do not depend on which league the reader has open, so the rest of the list is a
    /// fallback worth having: a snapshot outlives its version, and the replacement is only ever named
    /// by the catalogue.
    /// </summary>
    private async Task<IReadOnlyList<LeagueInfo>> CatalogueLeaguesAsync(
        LeagueInfo league,
        CancellationToken cancellationToken)
    {
        try
        {
            var index = await _client.GetIndexStateAsync(cancellationToken).ConfigureAwait(false);
            var leagues = index.BuildLeagues.ToList();
            if (leagues.Count == 0)
            {
                // empty is a shape, not an absence: keep the bytes so the next round reads the JSON
                // instead of inferring from what a parser left behind
                var saved = _store.SaveDiagnostic($"index-state", _client.LastCataloguePayload);
                _client.Log?.Invoke(
                    "ladder notables: the catalogue carried no build leagues - " +
                    _client.LastCatalogueSummary +
                    (saved.Length > 0 ? " · saved to " + saved : string.Empty));
            }
            else
            {
                // the catalogue publishes hundreds of leagues and none of them carry a version, so
                // naming them all buries the log under a private league roll call; the count and the
                // number with a version are the two facts that decide what happens next
                var versioned = leagues.Count(candidate => candidate.Version.Length > 0);
                _client.Log?.Invoke(
                    $"ladder notables: catalogue says {leagues.Count} build leagues, {versioned} with a version" +
                    (versioned > 0
                        ? ": " + string.Join(", ", leagues
                            .Where(candidate => candidate.Version.Length > 0)
                            .Take(4)
                            .Select(candidate => $"{candidate.Name} on {candidate.Version}"))
                        : string.Empty));
            }
            return leagues
                .OrderByDescending(l => string.Equals(l.Url, league.Url, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(l.Name, league.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            _client.Log?.Invoke($"ladder notables: could not read the league catalogue - {ex.Message}");
            return Array.Empty<LeagueInfo>();
        }
    }

    /// <param name="Raw">The bytes, kept so a response nobody recognises can be stored and read.</param>
    private sealed record NotablesResponse(SearchResponse Index, IReadOnlyDictionary<string, string[]> Dictionaries, byte[] Raw);

    /// <summary>
    /// The league as the snapshot knew it. An empty version means the snapshot predates the field, in
    /// which case there is nothing to pin to and the live league is the only answer.
    /// </summary>
    private static LeagueInfo PinnedToSnapshot(SnapshotDocument document, LeagueInfo league)
    {
        if (string.IsNullOrWhiteSpace(document.SnapshotVersion)
            || string.Equals(document.SnapshotVersion, league.Version, StringComparison.Ordinal))
        {
            return league;
        }

        return new LeagueInfo
        {
            Name = league.Name,
            Url = league.Url,
            SnapshotName = string.IsNullOrWhiteSpace(document.SnapshotName) ? league.SnapshotName : document.SnapshotName,
            Version = document.SnapshotVersion,
            Type = league.Type,
            IsChallenge = league.IsChallenge,
            IsHardcore = league.IsHardcore,
            IsSsf = league.IsSsf,
            IsRuthless = league.IsRuthless,
        };
    }

    /// <summary>
    /// The notable ranking out of the site's own page for this gem, and — when the table is only there
    /// once a cluster size is chosen — a second read of whichever link on that page says so.
    /// </summary>
    private async Task<NotablesPageScraper.PageRead> ReadPageNotablesAsync(
        SkillStat skill,
        LeagueInfo league,
        CancellationToken cancellationToken)
    {
        var slug = league.Url.Trim('/');
        slug = slug.Contains('/') ? slug[(slug.LastIndexOf('/') + 1)..] : slug;

        var path = BuildsPageScraper.PagePath(slug, skill.Name);
        _client.Log?.Invoke($"ladder notables: {skill.Name} - the table should be on {path}");

        var html = await TryReadPageAsync(path, skill, cancellationToken).ConfigureAwait(false);
        if (html.Length == 0)
        {
            // say it: an empty page used to return here in silence, which read exactly like the page
            // reader not existing at all
            _client.Log?.Invoke($"ladder notables: {skill.Name} - the builds page came back empty");
        }

        var page = NotablesPageScraper.Read(html, IsClusterNotable, CanonicalNotable, skill.BuildCount);
        _client.Log?.Invoke(
            $"ladder notables: {skill.Name} page: {page.Rows.Count} notables, " +
            $"bench {(page.Bench > 0 ? page.Bench : skill.BuildCount)}, {page.ClusterLinks.Count} cluster links");
        Debug.WriteLine("[forever-exiled] ladder notables page report");
        Debug.WriteLine(page.Report);

        if (page.Rows.Count >= 3)
        {
            return page;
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

            if (page.Rows.Count >= 3)
            {
                return page;
            }
        }

        // a page we cannot read is the only witness to why: keep it, and say where
        var saved = _store.SaveDiagnosticText($"ladder-notables-{skill.Name}-page", html);
        _client.Log?.Invoke(
            $"ladder notables: {skill.Name} - no notable ranking in the page this app recognises." +
            $"{(saved.Length > 0 ? " Markup saved to " + saved : string.Empty)}" +
            $" {page.Report.Replace(Environment.NewLine, " ")}");
        return page;
    }

    private async Task<string> TryReadPageAsync(string path, SkillStat skill, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.ReadPageAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (RateLimitedException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            _client.Log?.Invoke($"ladder notables: {skill.Name} page {path} failed - {ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>
    /// Which build endpoints still answer. The catalogue stopped publishing version hashes, and every
    /// builds request is addressed by one, so the alternatives are probed once and named in the log:
    /// a league slug in the version slot, a version-less route, and the two plausible catalogue
    /// endpoints. A 200 with bytes is the whole answer; a 404 says the route is gone.
    /// </summary>
    private async Task ProbeBuildEndpointsAsync(SkillStat skill, LeagueInfo league, CancellationToken cancellationToken)
    {
        if (_buildEndpointsProbed)
        {
            return;
        }

        _buildEndpointsProbed = true;
        var query = $"?overview={league.SnapshotName}&type=exp&sort=dps&skills={Uri.EscapeDataString(skill.Name)}";
        var probes = new List<string>
        {
            $"poe1/api/builds/{league.Url}/search{query}",
            $"poe1/api/builds/{league.Url}/latest/search{query}",
            $"poe1/api/builds/search{query}",
            $"poe1/api/builds/latest/search{query}",
            "poe1/api/data/build-league-versions",
            "poe1/api/data/build-leagues",
            "poe1/api/builds/versions",
            "poe1/api/data/snapshot-versions",
        };

        foreach (var probe in probes)
        {
            try
            {
                var bytes = await _client.ProbeAsync(probe, cancellationToken).ConfigureAwait(false);
                // the length says whether a route lives; the opening characters say what it answers with,
                // which is the difference between a ladder and an error page served as 200
                var opening = string.Join(
                    ' ',
                    System.Text.Encoding.UTF8
                        .GetString(bytes, 0, Math.Min(bytes.Length, 160))
                        .Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
                while (opening.Contains("  ", StringComparison.Ordinal))
                {
                    opening = opening.Replace("  ", " ", StringComparison.Ordinal);
                }

                _client.Log?.Invoke(
                    $"ladder notables: probe {probe} -> 200, {bytes.Length:N0} bytes: {opening}");
                _store.SaveDiagnostic("build-probe", bytes);
            }
            catch (RateLimitedException)
            {
                throw;
            }
            catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
            {
                _client.Log?.Invoke($"ladder notables: probe {probe} -> {ex.Message}");
            }
        }
    }

    /// <summary>One filtered search for a gem, raw bytes kept beside the parsed view.</summary>
    private async Task<NotablesResponse?> ReadNotablesResponseAsync(
        SkillStat skill,
        LeagueInfo league,
        CancellationToken cancellationToken,
        bool filtered = true)
    {
        try
        {
            var raw = await _client.SearchRawAsync(
                league,
                filtered
                    ? new Dictionary<string, string>(StringComparer.Ordinal) { ["skills"] = skill.Name }
                    : null,
                cancellationToken).ConfigureAwait(false);

            var response = SearchResponseParser.Parse(raw);
            var dictionaries = response.DictionaryHashes.Count > 0
                ? await _client.GetDictionariesAsync(response, cancellationToken).ConfigureAwait(false)
                : new Dictionary<string, string[]>(StringComparer.Ordinal);

            return new NotablesResponse(response, dictionaries, raw);
        }
        catch (RateLimitedException)
        {
            // the one failure that gets worse by asking again: let the caller stop rather than retry
            // against another version
            throw;
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            _client.Log?.Invoke($"ladder notables: {skill.Name} on {league.Version} failed - {ex.Message}");
            return null;
        }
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

        progress?.Report(new SyncProgress("Ladder", "Reading league aggregate", 0, 1));

        var first = await _client.SearchAsync(league, null, cancellationToken).ConfigureAwait(false);
        var dictionaries = await _client.GetDictionariesAsync(first, cancellationToken).ConfigureAwait(false);
        var unfilteredRows = SearchResponseParser.ExtractRows(first, dictionaries, _client.Log);

        // poe.ninja answers the same call with the aggregate buckets only when the
        // `overview` value it wants is not the one we sent, and the site's own pages use
        // the league slug. Try that before concluding the ladder has no rows.
        var overview = league.SnapshotName;
        var ladderWarning = string.Empty;

        if (unfilteredRows.Count == 0 && first.Total > 0 &&
            !string.Equals(league.SnapshotName, league.Url, StringComparison.OrdinalIgnoreCase))
        {
            _client.Log?.Invoke(
                $"no ladder rows for overview={league.SnapshotName}: {SearchResponseParser.Describe(first)}");

            var retry = await _client.SearchAsync(league, null, cancellationToken, league.Url).ConfigureAwait(false);
            var retryDictionaries = retry.DictionaryHashes.Count > 0
                ? await _client.GetDictionariesAsync(retry, cancellationToken).ConfigureAwait(false)
                : dictionaries;
            var retryRows = SearchResponseParser.ExtractRows(retry, retryDictionaries, _client.Log);

            if (retryRows.Count > 0)
            {
                _client.Log?.Invoke($"ladder rows arrived with overview={league.Url}");
                overview = league.Url;
                first = retry;
                dictionaries = retryDictionaries;
                unfilteredRows = retryRows;
            }
            else
            {
                ladderWarning =
                    $"poe.ninja reported {first.Total:N0} builds but returned no ladder rows, " +
                    $"so there are no per-build DPS values or characters to sample. " +
                    $"Response: {SearchResponseParser.Describe(retry)}. " +
                    "Run the capture tool with --diagnose to dump the payload.";
            }
        }
        else if (unfilteredRows.Count == 0 && first.Total > 0)
        {
            ladderWarning =
                $"poe.ninja reported {first.Total:N0} builds but returned no ladder rows, " +
                $"so there are no per-build DPS values or characters to sample. " +
                $"Response: {SearchResponseParser.Describe(first)}. " +
                "Run the capture tool with --diagnose to dump the payload.";
        }

        if (unfilteredRows.Count == 0)
        {
            try
            {
                var scraped = await _client.ScrapeBuildsAsync(league, null, cancellationToken).ConfigureAwait(false);
                if (scraped.Count > 0)
                {
                    unfilteredRows = scraped;
                    ladderWarning = string.Empty;
                    _client.Log?.Invoke($"ladder read from the league page ({scraped.Count} rows)");
                }
            }
            catch (RateLimitedException)
            {
                throw;
            }
            catch (PoeDataException ex)
            {
                _client.Log?.Invoke($"builds page failed: {ex.Message}");
            }
        }

        // the ordering the whole app leans on is the ladder's own DPS. Without it the
        // sample is just the site's row order, and saying "top-DPS" would be a lie.
        var rowsWithDps = unfilteredRows.Count(row => row.Dps > 0);
        var dpsMissing = unfilteredRows.Count > 0 && rowsWithDps == 0;

        if (dpsMissing)
        {
            var detail = $"no ladder row carried a DPS value ({unfilteredRows.Count} rows read), " +
                         $"so builds are sampled in poe.ninja's order instead of by DPS. " +
                         $"Response: {SearchResponseParser.Describe(first)}";
            ladderWarning = ladderWarning.Length > 0 ? ladderWarning : detail;
            _client.Log?.Invoke(detail);
        }
        else if (unfilteredRows.Count > 0)
        {
            _client.Log?.Invoke(
                $"ladder rows: {unfilteredRows.Count}, with DPS: {rowsWithDps}, " +
                $"highest {unfilteredRows.Max(r => r.Dps):N0} (sort=dps)");
        }

        if (ladderWarning.Length > 0)
        {
            _client.Log?.Invoke(ladderWarning);
        }

        var totalBuilds = first.Total > 0 ? first.Total : unfilteredRows.Count;

        var counts = ReadSkillCounts(first, dictionaries, unfilteredRows);
        var candidates = counts
            .Select(c => new
            {
                c.Name,
                c.Count,
                Share = totalBuilds > 0 ? c.Count * 100.0 / totalBuilds : 0,
            })
            .Where(c => c.Share >= settings.MinPopularityPercent && c.Name.Length > 0)
            .OrderByDescending(c => c.Count)
            .Take(Math.Max(1, settings.MaxSkills))
            .ToList();

        if (candidates.Count == 0)
        {
            throw new PoeDataException(
                "poe.ninja returned no skills above the popularity threshold. The snapshot format may have changed - try refreshing, or switch to another league.");
        }

        var denominator = candidates.Count + 1;
        var skills = new List<SkillStat>(candidates.Count);

        // a skill whose request failed or was rate limited has no builds and no DPS; staying
        // quiet about that is how the rail ends up full of dashes with no explanation
        var ungraded = new List<string>();
        RateLimitedException? pause = null;

        // Quick mode: one request already returned every ladder row poe.ninja is willing to
        // hand over, so group those by skill instead of asking again per skill. Full mode
        // spends a request per skill to see more of that skill's builds.
        //
        // Some deployments answer the unfiltered call with the aggregate buckets alone. Quick
        // mode is then pointless - there is nothing to group - so fall back to per-skill
        // requests rather than producing skills with no builds behind them.
        var gradeEverySkill = settings.GradeEverySkill;

        // One shared ladder page describes almost nothing: with sort=dps it holds the league's
        // top builds, which belong to a handful of skills, so grouping it leaves twenty skills
        // with no builds and no DPS. Quick mode therefore grades per skill as soon as the shared
        // page fails to cover a quarter of them - a fast path, not a broken one.
        if (!gradeEverySkill)
        {
            var covered = new HashSet<string>(
                unfilteredRows.Select(row => row.MainSkill),
                StringComparer.OrdinalIgnoreCase);

            var blind = candidates.Count(candidate => !covered.Contains(candidate.Name));

            if (unfilteredRows.Count == 0 || blind * 4 >= candidates.Count)
            {
                gradeEverySkill = true;
                _client.Log?.Invoke(
                    unfilteredRows.Count == 0
                        ? "unfiltered search returned no rows: grading one request at a time"
                        : $"one ladder page covered {candidates.Count - blind} of {candidates.Count} skills: " +
                          "grading the rest one request at a time");
            }
        }

        _client.Log?.Invoke(
            $"grading {(gradeEverySkill ? "each skill from its own page" : "from the single ladder page")} " +
            $"({candidates.Count} skills, {unfilteredRows.Count} ladder rows)");

        if (!gradeEverySkill)
        {
            progress?.Report(new SyncProgress(
                "Ladder",
                $"Grouping {unfilteredRows.Count} ladder rows by skill",
                1,
                2));
        }

        // said once, not once per skill: the bucket's name is worth knowing when the site renames it,
        // and twenty identical lines are not
        var ladderSourceLogged = false;

        for (var index = 0; index < candidates.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidate = candidates[index];
            if (gradeEverySkill)
            {
                progress?.Report(new SyncProgress(
                    "Ladder",
                    $"Grading {candidate.Name}",
                    index + 1,
                    denominator));
            }

            var rows = unfilteredRows
                .Where(r => string.Equals(r.MainSkill, candidate.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var buildCount = candidate.Count;
            var ladderNotables = LadderNotableIndex.Empty;
            var ladderBuilds = 0;

            // The search API is the ladder: its per-skill responses carry a column named after
            // the skill ("dps-Righteous Fire.total"), which is the number the site's own table
            // shows once a skill is selected.
            if (gradeEverySkill)
            {
                try
                {
                    var filtered = await _client.SearchAsync(
                        league,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["skills"] = candidate.Name },
                        cancellationToken,
                        overview).ConfigureAwait(false);

                    var filteredDictionaries = filtered.DictionaryHashes.Count > 0
                        ? await _client.GetDictionariesAsync(filtered, cancellationToken).ConfigureAwait(false)
                        : dictionaries;

                    var filteredRows = SearchResponseParser.ExtractRows(filtered, filteredDictionaries, _client.Log);
                    if (filteredRows.Count > 0)
                    {
                        rows = filteredRows;
                    }

                    if (filtered.Total > 0)
                    {
                        buildCount = filtered.Total;
                    }

                    // the same response carries what this gem's builds wear, counted by the site over
                    // all of them - the numbers its own notables card is drawn from. One request, no
                    // character opened: the card stops being a survey of twenty builds.
                    ladderNotables = LadderNotables.Read(filtered, filteredDictionaries, IsClusterNotable);
                    ladderBuilds = filtered.Total > 0 ? filtered.Total : candidate.Count;

                    if (!ladderSourceLogged && ladderNotables.HasRows)
                    {
                        ladderSourceLogged = true;
                        _client.Log?.Invoke(
                            $"ladder notables: \"{ladderNotables.DimensionId}\" holds {ladderNotables.Matched} cluster " +
                            $"notables of {ladderNotables.Resolved} entries - {candidate.Name} counted over {ladderBuilds} builds");
                    }
                }
                catch (RateLimitedException ex)
                {
                    // splitting the ladder over twenty requests is exactly what earns a pause;
                    // keep what was graded and stop asking
                    pause = ex;
                    for (var rest = index; rest < candidates.Count; rest++)
                    {
                        ungraded.Add(candidates[rest].Name);
                    }

                    _client.Log?.Invoke($"skill {candidate.Name}: {ex.Message}");
                    break;
                }
                catch (PoeDataException ex)
                {
                    ungraded.Add(candidate.Name);
                    _client.Log?.Invoke($"skill {candidate.Name}: {ex.Message}");
                }
            }

            // The builds page is a client-rendered shell - it arrives with no rows in it - so it
            // is only worth one request when the API left this skill with nothing at all.
            if (rows.Count == 0 && settings.PreferCharacterPages && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var scraped = await _client.ScrapeBuildsAsync(league, candidate.Name, cancellationToken)
                        .ConfigureAwait(false);

                    if (scraped.Count > 0)
                    {
                        rows = scraped;
                        buildCount = Math.Max(buildCount, scraped.Count);
                    }
                }
                catch (RateLimitedException ex)
                {
                    pause = ex;
                    _client.Log?.Invoke($"skill {candidate.Name}: {ex.Message}");
                }
                catch (PoeDataException ex)
                {
                    _client.Log?.Invoke($"skill {candidate.Name}: builds page failed ({ex.Message})");
                }
            }

            foreach (var row in rows)
            {
                if (row.MainSkill.Length == 0)
                {
                    row.MainSkill = candidate.Name;
                }
            }

            var graded = rows
                .Where(r => r.Dps > 0)
                .OrderByDescending(r => r.Dps)
                .ToList();

            // no DPS in the ladder (a parsing gap, or a league that does not publish it):
            // keep the rows in the site's order so the sampler still has characters to visit
            var orderable = graded.Count > 0 ? graded : rows;
            var dpsValues = graded.Select(r => r.Dps).ToList();

            skills.Add(new SkillStat
            {
                Name = candidate.Name,
                BuildCount = buildCount,
                PopularityPercent = Math.Round(candidate.Share, 2),
                AverageDps = dpsValues.Count > 0 ? dpsValues.Average() : 0,
                PeakDps = dpsValues.Count > 0 ? dpsValues[0] : 0,
                MedianDps = Median(dpsValues),
                DamageType = DamageTypes.Classify(candidate.Name),
                // class shares over the rows we actually have, not over the skill's league-wide
                // build count: those rows are a page of the skill, and dividing them by the whole
                // population made "Slayer · 5%" out of a class the site shows at 34%
                Classes = ClassShares.From(orderable),
                // The tracked set is exactly the depth chosen in Settings: 20 there means twenty
                // builds per skill here. A fixed 40 ignored that number and produced a card that
                // said "x of 40" beside a setting that said 20.
                TopBuilds = orderable.Take(Math.Clamp(settings.SampleDepth, 1, 200)).ToList(),
                LadderNotables = ladderNotables.Rows.ToList(),
                LadderBuilds = ladderNotables.HasRows ? ladderBuilds : 0,
                LadderVersion = ladderNotables.HasRows ? league.Version : string.Empty,
            });
        }

        if (!ladderSourceLogged && IsClusterNotable is not null)
        {
            _client.Log?.Invoke(
                "ladder notables: no bucket in the search response carried cluster notables, so the " +
                "whole-gem ranking falls back to the sampled builds");
        }

        BorrowBaseGemDps(skills);

        var missing = skills
            .Where(s => s.TopBuilds.Count == 0)
            .Select(s => s.Name)
            .Concat(ungraded)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (missing.Count > 0 && ladderWarning.Length == 0)
        {
            var examples = string.Join(", ", missing.Take(4)) + (missing.Count > 4 ? ", …" : string.Empty);
            ladderWarning = pause is not null
                ? $"{missing.Count} of {candidates.Count} skills were not graded - {pause.Message}"
                : $"{missing.Count} of {candidates.Count} skills came back without builds ({examples}), " +
                  "so their DPS is unknown until they answer. Press SYNC again to retry them.";
            _client.Log?.Invoke(ladderWarning);
        }

        // rows on disk but no skill owns them: the skills column did not resolve, so every
        // build is invisible to the lab even though the ladder answered
        if (ladderWarning.Length == 0 && unfilteredRows.Count > 0 && skills.All(s => s.TopBuilds.Count == 0))
        {
            var unattributed = unfilteredRows.Count(r => r.MainSkill.Length == 0);
            ladderWarning =
                $"Read {unfilteredRows.Count} ladder rows but could not attribute them to a skill " +
                $"({unattributed} had no resolvable main skill), so there are no builds to sample. " +
                $"Response: {SearchResponseParser.Describe(first)}";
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
            LadderDpsMissing = dpsMissing,
            LadderRowCount = unfilteredRows.Count,
            LadderDpsRows = rowsWithDps,
            LadderResponseSummary = SearchResponseParser.Describe(first),
            Skills = skills
                .OrderByDescending(s => s.PeakDps)
                .ThenByDescending(s => s.AverageDps)
                .ThenByDescending(s => s.BuildCount)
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
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        LastSamplingError = string.Empty;

        var skill = document.Skills.FirstOrDefault(s =>
            string.Equals(s.Name, skillName, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
        {
            return document;
        }

        var sampled = new HashSet<string>(
            document.Characters.Select(c => c.Key),
            StringComparer.OrdinalIgnoreCase);

        var targets = NextSampleTargets(skill.TopBuilds, sampled, depth);

        if (targets.Count == 0)
        {
            progress?.Report(new SyncProgress("Sampling", $"{skillName} is already sampled", 1, 1));
            return document;
        }

        var league = ToLeague(document);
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

            try
            {
                var character = await _client.GetCharacterAsync(league, target, cancellationToken).ConfigureAwait(false);
                character.MainSkill = skillName;
                character.League = document.LeagueName;
                if (character.Dps <= 0)
                {
                    character.Dps = target.Dps;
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

                failedInARow++;
                if (failedInARow >= 3 && added == 0)
                {
                    // every contract for this endpoint is failing: stop before the rate
                    // limit punishes the app for requests that cannot succeed anyway
                    LastSamplingError = ex.Message;
                    progress?.Report(new SyncProgress(
                        "Sampling",
                        $"{skillName}: character sheets unreadable ({ex.Message})",
                        targets.Count,
                        targets.Count));
                    return document;
                }
            }

            completed++;
        }

        document.GeneratedAt = DateTimeOffset.UtcNow;
        _store.SaveSnapshot(document);

        progress?.Report(new SyncProgress("Sampling", $"{skillName} sampled", targets.Count, targets.Count));
        return document;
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
        for (var i = 0; i < skills.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var inner = new Progress<SyncProgress>(tick => progress?.Report(
                new SyncProgress("Sampling", $"[{i + 1}/{skills.Count}] {tick.Message}", tick.Completed, tick.Total)));

            try
            {
                document = await SampleSkillAsync(document, skills[i], depth, inner, cancellationToken)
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

    private static List<(string Name, int Count)> ReadSkillCounts(
        SearchResponse response,
        IReadOnlyDictionary<string, string[]> dictionaries,
        List<BuildRef> unfilteredRows)
    {
        var dimension = response.FindDimension("skills")
                        ?? response.FindDimension("gem")
                        ?? response.FindDimension("skill")
                        ?? response.FindDimension("mainSkill");

        if (dimension is not null)
        {
            var resolved = response.ResolveDimension(dimension, dictionaries);
            if (resolved.Count > 0)
            {
                return resolved;
            }
        }

        // Fallback: derive popularity from the ladder rows we did get.
        return unfilteredRows
            .Where(r => r.MainSkill.Length > 0)
            .GroupBy(r => r.MainSkill, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.First().MainSkill, Count: g.Count()))
            .OrderByDescending(t => t.Count)
            .ToList();
    }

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
