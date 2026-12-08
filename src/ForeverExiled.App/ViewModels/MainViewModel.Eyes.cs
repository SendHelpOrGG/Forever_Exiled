using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// The Watcher's Eyes tab: which aura modifiers the ladder's unique jewels actually carry, and what
/// each set of them is worth.
///
/// The census behind it is the cluster screen's crawl turned at a unique jewel: the gems at or above
/// the popularity floor, the top-DPS builds of each of their own ladder pages, one character page per
/// build, and the jewels read out of the item tooltips that page draws on hover. Nothing here asks the
/// site's API for anything - the items are not in it.
///
/// Every share on the screen is of the builds that wear a Watcher's Eye, and the header prints both
/// numbers, so a 40% beside a sample of ninety-six is never read as a share of the league.
/// </summary>
public partial class MainViewModel
{
    /// <summary>The ranked sets of modifiers, one row each.</summary>
    public ObservableCollection<EyeComboItem> EyeCombos { get; } = new();

    /// <summary>The individual modifiers, most rolled first.</summary>
    public ObservableCollection<LeaderItem> EyeMods { get; } = new();

    /// <summary>How many builds of each gem were opened, and how many of those wear one.</summary>
    public ObservableCollection<LeaderItem> EyeSkills { get; } = new();

    [ObservableProperty]
    private string _eyesWearText = string.Empty;

    /// <summary>The three numbers over the cards: pages opened, builds wearing one, jewels read.</summary>
    [ObservableProperty]
    private string _eyesBuildsText = "0";

    [ObservableProperty]
    private string _eyesWearersText = "0";

    [ObservableProperty]
    private string _eyesJewelsText = "0";

    /// <summary>"96 builds opened · 31 wearing one · 34 jewels read" - the census in three numbers.</summary>
    [ObservableProperty]
    private string _eyesSampleText = string.Empty;

    /// <summary>What the crawl is: the gems at the floor, the depth, and that the pages are read, not asked.</summary>
    [ObservableProperty]
    private string _eyesHintText = string.Empty;

    /// <summary>"of the 31 builds wearing a Watcher's Eye" - the bench under every share on the screen.</summary>
    [ObservableProperty]
    private string _eyesScopeText = string.Empty;

    [ObservableProperty]
    private string _eyesResourceNote = string.Empty;

    [ObservableProperty]
    private bool _hasEyeCombos;

    /// <summary>
    /// The last census's own accounting - asked, read, and the gems whose ladder page never rendered -
    /// or empty when the pass answered everything it asked. It is on the panel rather than only in the
    /// log because the screen above it prints a conclusion: a sample of thirty stands in front of a
    /// question about three hundred and sixty, and the sentence has to say so.
    /// </summary>
    /// <summary>
    /// How many builds of each gem the census opens: the sample depth from the settings, and never
    /// fewer than <see cref="SyncService.WatcherSampleDepth"/> however the ladder was cut - a gem
    /// contributes twenty builds or the pass has no business calling itself a census of that gem.
    /// </summary>
    public int EyeDepth => Math.Max(SyncService.WatcherSampleDepth, _settings.SampleDepth);

    [ObservableProperty]
    private string _eyesRunNote = string.Empty;

    public bool HasEyesRunNote => EyesRunNote.Length > 0;

    partial void OnEyesRunNoteChanged(string value) => OnPropertyChanged(nameof(HasEyesRunNote));

    [ObservableProperty]
    private bool _showEyeEmptyState = true;

    [ObservableProperty]
    private string _eyeEmptyTitle = string.Empty;

    [ObservableProperty]
    private string _eyeEmptyMessage = string.Empty;

    [ObservableProperty]
    private bool _hasEyeMods;

    [ObservableProperty]
    private bool _hasEyeSkills;

    /// <summary>Disabled while the census runs, so two presses cannot open the same pages twice.</summary>
    [ObservableProperty]
    private bool _canReadEyes = true;

    /// <summary>
    /// Rebuilds the whole tab from the current analysis. Called on every publish and on every arrival
    /// at the tab, so a sync that read characters for their cluster jewels fills the eye screen with
    /// whatever those same pages carried.
    /// </summary>
    private void RebuildEyes()
    {
        // the second pane is the same census read the other way round - one gem's characters instead of
        // one modifier's builds - so a census that lands here fills both without a second press
        RebuildEyeGems();

        var report = _analysis.WatchersEyes;
        var bench = report.BuildsWithEye;

        var caption = bench > 0
            ? $"of the {bench} build{(bench == 1 ? string.Empty : "s")} wearing a Watcher's Eye"
            : "of the builds wearing a Watcher's Eye";

        EyesScopeText = bench > 0 ? caption : string.Empty;

        EyesWearText = report.BuildsRead == 0
            ? "No character page has been read for its jewels yet"
            : $"{DpsFormatter.Count(report.BuildsWithEye)} of {DpsFormatter.Count(report.BuildsRead)} builds opened wear one";

        EyesSampleText = report.BuildsRead == 0
            ? "0 builds opened"
            : string.Join(" · ",
                DpsFormatter.Count(report.BuildsRead) + " builds opened",
                DpsFormatter.Count(report.BuildsWithEye) + " wearing one",
                DpsFormatter.Count(report.EyesRead) + (report.EyesRead == 1 ? " jewel read" : " jewels read"));

        EyesBuildsText = DpsFormatter.Count(report.BuildsRead);
        EyesWearersText = DpsFormatter.Count(report.BuildsWithEye);
        EyesJewelsText = DpsFormatter.Count(report.EyesRead);

        EyesRunNote = IsSampleData ? string.Empty : _sync.LastEyeCensusNote;

        // the demo carries generated eyes, so the line that describes the crawl has to say which of
        // the two it is describing: a sentence about twenty pages a gem over a file that never touched
        // the network is exactly the kind of quiet lie the sample badge exists to prevent
        var depth = EyeDepth;

        EyesHintText = IsSampleData
            ? $"demo jewels · a live census would read the top {depth} builds of every gem " +
              $"at or above {DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity, one page each"
            : $"top {depth} builds of every gem at or above " +
              $"{DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity, one page each, " +
              "read from the items the page carries - no hovering unless it carries none";

        var resourceNote = report.ResourceModsSeen > 0
            ? $"{DpsFormatter.Count(report.ResourceModsSeen)} implicit " +
              $"line{(report.ResourceModsSeen == 1 ? string.Empty : "s")} (increased maximum life, mana, " +
              "energy shield) read and left out of the ranking"
            : string.Empty;

        // a jewel carrying nothing but the three implicits is worn and counted and is not a combination:
        // the ranking is what a build takes the jewel for, and those lines are not it
        var resourceOnlyNote = report.EyesResourceOnly > 0
            ? $"{DpsFormatter.Count(report.EyesResourceOnly)} " +
              $"jewel{(report.EyesResourceOnly == 1 ? string.Empty : "s")} carried nothing but the three " +
              "implicits - counted, not ranked"
            : string.Empty;

        // and a jewel with no modifier at all is not a jewel: the jewel always rolls two or three, so it
        // is a tooltip the read missed, and this only ever holds for a snapshot an older build wrote
        var emptyNote = report.EyesWithoutMods > 0
            ? $"{DpsFormatter.Count(report.EyesWithoutMods)} jewel{(report.EyesWithoutMods == 1 ? string.Empty : "s")} " +
              "came back with no modifier at all - an older read, and not a jewel"
            : string.Empty;

        EyesResourceNote = string.Join(
            " · ",
            new[] { resourceNote, resourceOnlyNote, emptyNote }.Where(note => note.Length > 0));

        // ── the modifier sets ────────────────────────────────────────────────────────────────
        var combos = report.Combos.Take(12).ToList();

        for (var i = 0; i < combos.Count; i++)
        {
            if (i < EyeCombos.Count)
            {
                EyeCombos[i].Apply(combos[i], i + 1, bench, caption);
            }
            else
            {
                EyeCombos.Add(new EyeComboItem(combos[i], i + 1, bench, caption));
            }
        }

        while (EyeCombos.Count > combos.Count)
        {
            EyeCombos.RemoveAt(EyeCombos.Count - 1);
        }

        HasEyeCombos = EyeCombos.Count > 0;

        // ── the modifiers ────────────────────────────────────────────────────────────────────
        SyncNotableRows(EyeMods, report.Mods.Select(mod => new LeaderItem(
            mod.Pattern,
            DpsFormatter.Share(Math.Clamp(mod.Percent, 0, 100)),
            $"{mod.Sample} · {mod.Count} of {bench} builds wearing one" +
                (mod.Aura.Length > 0 ? $" · {mod.Aura}" : string.Empty),
            Math.Clamp(mod.Percent, 0, 100),
            ThemeManager.ColorOf("Highlight"),
            string.Empty)).ToList());

        HasEyeMods = EyeMods.Count > 0;

        // ── the per-gem coverage ─────────────────────────────────────────────────────────────
        SyncNotableRows(EyeSkills, report.Skills
            .Where(row => row.BuildsRead > 0)
            .Take(12)
            .Select(row => new LeaderItem(
                row.Skill,
                $"{row.BuildsWithEye}/{row.BuildsRead}",
                $"{row.BuildsWithEye} of {row.BuildsRead} builds of {row.Skill} wear one · {row.EyesRead} " +
                    (row.EyesRead == 1 ? "jewel" : "jewels"),
                Math.Clamp(row.Percent, 0, 100),
                ThemeManager.ColorOf("Highlight"),
                string.Empty))
            .ToList());

        HasEyeSkills = EyeSkills.Count > 0;

        // ── nothing to show: say which kind of nothing it is ─────────────────────────────────
        ShowEyeEmptyState = !HasEyeCombos;

        if (HasEyeCombos)
        {
            Trace($"eyes: {report.BuildsWithEye} wearers of {report.BuildsRead} read, " +
                  $"{report.Combos.Count} sets, {report.Mods.Count} modifiers, {EyeCombos.Count} cards");
            return;
        }

        if (IsSampleData)
        {
            EyeEmptyTitle = "The demo snapshot has no jewels";
            EyeEmptyMessage = "Its characters are generated, so there are no item tooltips to read. "
                              + "Press SYNC on a live league, then READ EYES.";
        }
        else if (report.BuildsRead == 0)
        {
            EyeEmptyTitle = "No character pages read yet";
            EyeEmptyMessage = $"Press READ EYES to open the top {EyeDepth} builds of every "
                              + "gem and read the auras on the jewels they wear.";
        }
        else if (report.BuildsWithEye > 0)
        {
            // worn, and nothing rankable off them: either an older snapshot reading a jewel that always
            // rolls two or three modifiers and got none, or jewels whose every line was life and mana.
            // Saying "none of them wears one" here would be a statement the screen knows to be false.
            EyeEmptyTitle = report.EyesWithoutMods > 0
                ? "The jewels were found, their modifiers were not"
                : "Every eye in the sample carries nothing but the three implicits";

            EyeEmptyMessage = report.EyesWithoutMods > 0
                ? $"{report.BuildsWithEye} of the {report.BuildsRead} builds opened wear one, and the reader "
                  + "could not get a modifier off them. A Watcher's Eye always rolls two or three, so that is "
                  + "a tooltip this app missed - press READ EYES to read those pages again."
                : $"{report.BuildsWithEye} builds wear one and every one of those jewels printed nothing "
                  + "but the three implicits this screen leaves out. Nothing to rank.";
        }
        else if (_sync.LastEyeGemsUnread > 0)
        {
            // the census asked for twenty pages a gem and did not get them: saying "none of these builds
            // wears one" over a fragment of the sample is the sentence this screen keeps being wrong in
            EyeEmptyTitle = "The census did not finish";
            EyeEmptyMessage = $"{_sync.LastEyeGemsUnread} gem"
                              + (_sync.LastEyeGemsUnread == 1 ? string.Empty : "s")
                              + " answered nothing - their ladder pages never rendered, so no build of theirs "
                              + "was opened. What is counted above is the rest, and it is not the whole sample. "
                              + "The log says what each page opened with; press READ EYES to try again.";
        }
        else
        {
            EyeEmptyTitle = "No Watcher's Eye in this sample";
            EyeEmptyMessage = $"{report.BuildsRead} builds were opened and none of them wears one - "
                              + "they run a rare jewel in that socket or none.";
        }
    }

    /// <summary>
    /// Reads the census: the gems at the popularity floor, their top builds, one page each.
    ///
    /// It is a button rather than part of SYNC because it is a second crawl over the same pages - the
    /// cluster pass opens twelve builds a gem and this opens twenty - and a sync that silently doubled
    /// its own cost would make the button that starts it the last one anybody presses.
    /// </summary>
    [RelayCommand]
    private async Task ReadEyesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (IsSampleData)
        {
            StatusMessage = "The bundled demo snapshot is generated: there are no live character pages to read. "
                            + "Press SYNC on a live league first.";
            return;
        }

        if (_snapshot.Skills.Count == 0)
        {
            StatusMessage = "No skills are graded yet, so there is nothing to census. Press SYNC first.";
            return;
        }

        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;
        CanReadEyes = false;
        ClearError();
        BeginBusy(
            "WATCHER'S EYES",
            $"Reading the top {EyeDepth} builds of {_snapshot.Skills.Count} gems…");

        _store.AppendLog("census", "eyes: pressed");

        var progress = new Progress<SyncProgress>(OnSyncProgress);

        try
        {
            _snapshot = await _sync
                .SampleWatchersEyesAsync(_snapshot, EyeDepth, _settings.MinPopularityPercent, progress, token)
                .ConfigureAwait(true);

            Publish();

            var report = _analysis.WatchersEyes;
            StatusMessage = report.BuildsRead == 0
                ? "The census opened no pages: every gem's page came back without its builds. The log says which."
                : $"{DpsFormatter.Count(report.BuildsWithEye)} of {DpsFormatter.Count(report.BuildsRead)} builds wear a "
                  + $"Watcher's Eye · {DpsFormatter.Count(report.EyesRead)} jewels read · "
                  + $"{report.Mods.Count} aura modifiers ranked.";
        }
        catch (OperationCanceledException)
        {
            _store.AppendLog("census", "eyes: cancelled");
            StatusMessage = "Census cancelled. Whatever was read is saved.";
            Publish();
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException
                                       or TimeoutException or JsonException or InvalidOperationException)
        {
            _store.AppendLog("census", $"eyes: failed - {ex.GetType().Name}: {ex.Message}");
            ReportError("Watcher's Eye census failed", ex);
        }
        finally
        {
            CanReadEyes = true;
            EndBusy();
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    // ────────────────────────────────────── the second pane: one gem's builds ────────────────────────

    /// <summary>The gem the pane is showing, by name. Survives a rebuild that still covers it.</summary>
    private string _eyeGemPicked = string.Empty;

    /// <summary>The rail of gems the census read: one row each, tap to show its builds.</summary>
    public ObservableCollection<EyeGemItem> EyeGems { get; } = new();

    /// <summary>The picked gem's characters, most DPS first, with the jewel each one wears.</summary>
    public ObservableCollection<EyeBuildItem> EyeGemBuilds { get; } = new();

    /// <summary>True when the tab is showing one gem's builds instead of the modifier census.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EyeCensusPaneActive))]
    private bool _eyeGemsPaneActive;

    public bool EyeCensusPaneActive => !EyeGemsPaneActive;

    [ObservableProperty]
    private string _eyeGemTitle = string.Empty;

    /// <summary>"12 of 13 of its builds read wear one · 8 jewels" - the gem's own bench, said out loud.</summary>
    [ObservableProperty]
    private string _eyeGemSub = string.Empty;

    /// <summary>"GEM 4 OF 18" - where the pick sits on the rail.</summary>
    [ObservableProperty]
    private string _eyeGemNavText = string.Empty;

    [ObservableProperty]
    private string _eyeGemEmptyTitle = string.Empty;

    [ObservableProperty]
    private string _eyeGemEmptyText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEyeGemEmptyState))]
    private bool _hasEyeGemBuilds;

    public bool ShowEyeGemEmptyState => !HasEyeGemBuilds;

    [RelayCommand]
    private void ShowEyeCensusPane() => EyeGemsPaneActive = false;

    [RelayCommand]
    private void ShowEyeGemsPane()
    {
        EyeGemsPaneActive = true;
        BuildEyeGemBuilds();
    }

    [RelayCommand]
    private void NextEyeGem() => StepEyeGem(1);

    [RelayCommand]
    private void PreviousEyeGem() => StepEyeGem(-1);

    /// <summary>
    /// Rebuilds the gem rail from the census and re-shows the picked gem. The rail is the coverage list
    /// - a gem nobody read has nothing to list and is not offered - and it is synced in place, so a
    /// census that moves a gem up the order re-points its row instead of rebuilding the rail.
    /// </summary>
    private void RebuildEyeGems()
    {
        var rows = _analysis.WatchersEyes.Skills
            .Where(row => row.BuildsRead > 0)
            .ToList();

        for (var i = 0; i < rows.Count; i++)
        {
            var count = $"{rows[i].BuildsWithEye}/{rows[i].BuildsRead}";
            if (i < EyeGems.Count)
            {
                EyeGems[i].Apply(rows[i].Skill, count, false);
            }
            else
            {
                EyeGems.Add(new EyeGemItem(rows[i].Skill, count, PickEyeGem));
            }
        }

        while (EyeGems.Count > rows.Count)
        {
            EyeGems.RemoveAt(EyeGems.Count - 1);
        }

        // the pick survives a rebuild that still covers it, and falls back to the front of the rail
        // otherwise: a census that adds a gem must not move the one being read
        if (!EyeGems.Any(gem => string.Equals(gem.Name, _eyeGemPicked, StringComparison.OrdinalIgnoreCase)))
        {
            _eyeGemPicked = rows.Count > 0 ? rows[0].Skill : string.Empty;
        }

        foreach (var gem in EyeGems)
        {
            gem.Apply(gem.Name, gem.CountText,
                string.Equals(gem.Name, _eyeGemPicked, StringComparison.OrdinalIgnoreCase));
        }

        BuildEyeGemBuilds();
    }

    private void PickEyeGem(EyeGemItem picked)
    {
        _eyeGemPicked = picked.Name;

        foreach (var gem in EyeGems)
        {
            gem.Apply(gem.Name, gem.CountText, ReferenceEquals(gem, picked));
        }

        BuildEyeGemBuilds();
    }

    private void StepEyeGem(int step)
    {
        if (EyeGems.Count == 0)
        {
            return;
        }

        var at = -1;
        for (var i = 0; i < EyeGems.Count; i++)
        {
            if (string.Equals(EyeGems[i].Name, _eyeGemPicked, StringComparison.OrdinalIgnoreCase))
            {
                at = i;
                break;
            }
        }

        // it wraps: a rail is a ring when it is being stepped through, and stopping at the last gem
        // makes the next press do nothing, which reads as a broken button
        var next = at < 0 ? 0 : ((at + step) % EyeGems.Count + EyeGems.Count) % EyeGems.Count;
        PickEyeGem(EyeGems[next]);
    }

    /// <summary>
    /// The characters the pane lists for a gem: the ones that gem's ladder page named, which is the
    /// same set its coverage row counts - <see cref="CharacterSnapshot.SampledFor"/> when the census
    /// recorded it, and the character's own main skill on snapshots written before it did.
    /// </summary>
    private List<CharacterSnapshot> CharactersFor(string gem) =>
        _snapshot.Characters
            .Where(build => build.SampledFor.Count > 0
                ? build.SampledFor.Contains(gem, StringComparer.OrdinalIgnoreCase)
                : string.Equals(build.MainSkill, gem, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(build => build.Dps)
            .ThenBy(build => build.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void BuildEyeGemBuilds()
    {
        if (_eyeGemPicked.Length == 0)
        {
            EyeGemTitle = "No gem to show";
            EyeGemSub = string.Empty;
            EyeGemNavText = string.Empty;
            EyeGemEmptyTitle = "Nothing has been read yet";
            EyeGemEmptyText = "Read the census first: every gem it walks gets a row on the left here, " +
                "with the characters it opened and the jewel each of them wears.";
            SyncEyeGemBuilds(new List<CharacterSnapshot>());
            return;
        }

        var characters = CharactersFor(_eyeGemPicked);
        var read = characters.Count(build => build.WatcherEyesRead);
        var wearers = characters.Count(build => build.WatcherEyesRead && build.HasWatcherEye);
        var jewels = characters.Sum(build => build.WatcherEyes.Count);

        var at = 0;
        for (var i = 0; i < EyeGems.Count; i++)
        {
            if (string.Equals(EyeGems[i].Name, _eyeGemPicked, StringComparison.OrdinalIgnoreCase))
            {
                at = i + 1;
                break;
            }
        }

        EyeGemTitle = _eyeGemPicked;
        EyeGemNavText = EyeGems.Count > 0 ? $"GEM {at} OF {EyeGems.Count}" : string.Empty;
        EyeGemSub = read == 0
            ? $"none of its {DpsFormatter.Count(characters.Count)} characters has been read for items yet"
            : string.Join(" · ",
                $"{DpsFormatter.Count(wearers)} of {DpsFormatter.Count(read)} read wear one",
                DpsFormatter.Count(jewels) + (jewels == 1 ? " jewel" : " jewels"),
                "hover a character for the eye it runs");

        EyeGemEmptyTitle = characters.Count == 0 ? "No character for this gem" : "Their pages are unread";
        EyeGemEmptyText = characters.Count == 0
            ? "The rail lists gems by the builds the census opened for them, so this one has none yet - " +
              "press READ EYES on the census pane."
            : "Not one of this gem's characters has been opened for its items, so there is no eye to " +
              "show. Press READ EYES on the census pane.";

        SyncEyeGemBuilds(characters);
    }

    /// <summary>
    /// Re-points the build rows at the picked gem's characters. The rows are pooled: stepping gem to
    /// gem re-points twenty labels rather than destroying twenty views and building twenty again.
    /// </summary>
    private void SyncEyeGemBuilds(IReadOnlyList<CharacterSnapshot> characters)
    {
        for (var i = 0; i < characters.Count; i++)
        {
            if (i < EyeGemBuilds.Count)
            {
                EyeGemBuilds[i].Apply(characters[i]);
            }
            else
            {
                var row = new EyeBuildItem();
                row.Apply(characters[i]);
                EyeGemBuilds.Add(row);
            }
        }

        while (EyeGemBuilds.Count > characters.Count)
        {
            EyeGemBuilds.RemoveAt(EyeGemBuilds.Count - 1);
        }

        HasEyeGemBuilds = EyeGemBuilds.Count > 0;
    }
}
