using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// The Watcher's Eyes tab: which aura modifiers the builds in the document actually carry, and what
/// each set of them is worth.
///
/// Every row is drawn from the analysed document; nothing on this screen fetches anything. What fills it
/// next is the next data source's job, and it lands here as the same document shape.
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

    /// <summary>How many builds of each gem the document holds, and how many of those wear one.</summary>
    public ObservableCollection<LeaderItem> EyeSkills { get; } = new();

    [ObservableProperty]
    private string _eyesWearText = string.Empty;

    /// <summary>The three numbers over the cards: builds, builds wearing one, eyes carried.</summary>
    [ObservableProperty]
    private string _eyesBuildsText = "0";

    [ObservableProperty]
    private string _eyesWearersText = "0";

    [ObservableProperty]
    private string _eyesJewelsText = "0";

    /// <summary>"234 builds · 31 wearing one · 34 eyes" - the screen's own document in three numbers.</summary>
    [ObservableProperty]
    private string _eyesSampleText = string.Empty;

    /// <summary>How the sample was drawn: the gems at the floor, and how deep into each it goes.</summary>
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
    /// How many builds of each gem the sample reaches: the sample depth from the settings, and never
    /// fewer than twenty - a gem contributes twenty builds or its coverage row is reading a handful.
    /// It is a stated expectation, not a count: the screen prints it beside data it did not collect.
    /// </summary>
    public int EyeDepth => Math.Max(20, _settings.SampleDepth);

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

    /// <summary>
    /// Rebuilds the whole tab from the current analysis. Called on every publish and on every arrival at
    /// the tab: the eye screen is a second reading of the same characters the cluster tab counted.
    /// </summary>
    private void RebuildEyes()
    {
        // the second pane is the same sample read the other way round - one gem's characters instead of
        // one modifier's builds - so one pass over the document fills both
        RebuildEyeGems();

        var report = _analysis.WatchersEyes;
        var bench = report.BuildsWithEye;

        var caption = bench > 0
            ? $"of the {bench} build{(bench == 1 ? string.Empty : "s")} wearing a Watcher's Eye"
            : "of the builds wearing a Watcher's Eye";

        EyesScopeText = bench > 0 ? caption : string.Empty;

        EyesWearText = report.BuildsRead == 0
            ? "No build in the document carries a jewel yet"
            : $"{DpsFormatter.Count(report.BuildsWithEye)} of {DpsFormatter.Count(report.BuildsRead)} builds wear one";

        EyesSampleText = report.BuildsRead == 0
            ? "no builds in the document"
            : string.Join(" · ",
                DpsFormatter.Count(report.BuildsRead) + " builds",
                DpsFormatter.Count(report.BuildsWithEye) + " wearing one",
                DpsFormatter.Count(report.EyesRead) + (report.EyesRead == 1 ? " eye" : " eyes"));

        EyesBuildsText = DpsFormatter.Count(report.BuildsRead);
        EyesWearersText = DpsFormatter.Count(report.BuildsWithEye);
        EyesJewelsText = DpsFormatter.Count(report.EyesRead);

        // the sample is generated, so the line says how it was drawn rather than pretending it was
        // collected: the depth and the floor are the ones the generator used, and the sentence never
        // claims a page was opened
        var depth = EyeDepth;

        EyesHintText = $"sample jewels · drawn from the top {depth} builds of every gem " +
                       $"at or above {DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity, " +
                       "one character each";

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

        // a jewel with no modifier at all is a malformed entry in the document: the item always rolls
        // two or three lines, so it is counted and never ranked
        var emptyNote = report.EyesWithoutMods > 0
            ? $"{DpsFormatter.Count(report.EyesWithoutMods)} jewel{(report.EyesWithoutMods == 1 ? string.Empty : "s")} " +
              "carry no modifier at all - counted, not ranked"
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

        if (report.BuildsRead == 0)
        {
            EyeEmptyTitle = "The sample document carries no jewels";
            EyeEmptyMessage = "Nothing has been counted for this tab yet, so there is nothing to rank.";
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
                ? $"{report.BuildsWithEye} of the {report.BuildsRead} builds wear one, and no modifier came "
                  + "off them. A Watcher's Eye always rolls two or three, so the document is missing them."
                : $"{report.BuildsWithEye} builds wear one and every one of those jewels carries nothing "
                  + "but the three implicits this screen leaves out. Nothing to rank.";
        }
        else
        {
            EyeEmptyTitle = "No Watcher's Eye in this sample";
            EyeEmptyMessage = $"{report.BuildsRead} builds are in the sample and none of them wears one - "
                              + "they run a rare jewel in that socket or none.";
        }
    }

    // ────────────────────────────────────── the second pane: one gem's builds ────────────────────────

    /// <summary>The gem the pane is showing, by name. Survives a rebuild that still covers it.</summary>
    private string _eyeGemPicked = string.Empty;

    /// <summary>The rail of gems the document covers: one row each, tap to show its builds.</summary>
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
    /// Rebuilds the gem rail from the document and re-shows the picked gem. The rail is the coverage
    /// list - a gem with no builds has nothing to list and is not offered - and it is synced in place,
    /// so a document that moves a gem up the order re-points its row instead of rebuilding the rail.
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
        // otherwise: a document that adds a gem must not move the one being read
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
    /// The characters the pane lists for a gem: the ones the document puts under that gem, which is the
    /// same set its coverage row counts - <see cref="CharacterSnapshot.SampledFor"/> when the document
    /// records it, and the character's own main skill when it does not.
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
            EyeGemEmptyTitle = "No gem to show yet";
            EyeGemEmptyText = "Every gem the document covers gets a row on the left here, with the " +
                "characters behind it and the jewel each of them wears.";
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

        EyeGemEmptyTitle = characters.Count == 0 ? "No character for this gem" : "No jewel on record";
        EyeGemEmptyText = characters.Count == 0
            ? "The rail lists gems by the characters the document carries for them, so this one has none."
            : "None of this gem's characters carries a Watcher's Eye in the document, so there is no " +
              "jewel to show.";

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
