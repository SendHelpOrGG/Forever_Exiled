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
    /// The text the reader pasted: a hover card's words, or a Path of Building import code. It is here
    /// because the jewel's modifiers have no other way into this app that does not involve making a
    /// page draw them - and when the read is wrong, the fastest way to see what the parser does with
    /// one particular jewel is to hand it that jewel.
    /// </summary>
    [ObservableProperty]
    private string _pastedItemText = string.Empty;

    /// <summary>What the parser read out of <see cref="PastedItemText"/>.</summary>
    [ObservableProperty]
    private string _pastedItemResult = string.Empty;

    public bool HasPastedItemResult => PastedItemResult.Length > 0;

    partial void OnPastedItemResultChanged(string value) => OnPropertyChanged(nameof(HasPastedItemResult));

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

        // the demo carries generated eyes, so the line that describes the crawl has to say which of
        // the two it is describing: a sentence about twenty pages a gem over a file that never touched
        // the network is exactly the kind of quiet lie the sample badge exists to prevent
        EyesHintText = IsSampleData
            ? $"demo jewels · a live census would read the top {SyncService.WatcherSampleDepth} builds of every gem " +
              $"at or above {DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity, one page each"
            : $"top {SyncService.WatcherSampleDepth} builds of every gem at or above " +
              $"{DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity, one page each, " +
              "read from the item tooltips the site draws";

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
            EyeEmptyMessage = $"Press READ EYES to open the top {SyncService.WatcherSampleDepth} builds of every "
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
        else
        {
            EyeEmptyTitle = "No Watcher's Eye in this sample";
            EyeEmptyMessage = $"{report.BuildsRead} builds were opened and none of them wears one - "
                              + "they run a rare jewel in that socket or none.";
        }
    }

    /// <summary>
    /// Reads pasted text the way the census reads a page: an item card from a hover, or a Path of
    /// Building import code, which carries every item of a build as text - name, base and modifiers.
    ///
    /// It exists because "what does the parser make of this jewel" should be answerable without a
    /// crawl: when a read is wrong, the jewel in question can be handed over here and the answer is
    /// on the screen beside it.
    /// </summary>
    [RelayCommand]
    private void ReadPastedItem()
    {
        var text = (PastedItemText ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            PastedItemResult = "paste an item's card text, or a Path of Building import code, first.";
            return;
        }

        var eyes = new List<WatcherEye>();
        string source;

        if (PoeBuildCode.LooksLikeCode(text))
        {
            var xml = PoeBuildCode.Decode(text);
            if (xml is null)
            {
                PastedItemResult = "That looks like a Path of Building import code, but it did not decode: "
                                   + "nothing in it came back as a readable build.";
                return;
            }

            var items = PoeBuildCode.ItemTexts(xml);
            foreach (var item in items)
            {
                var eye = WatcherEyeParser.Parse(item);
                if (eye is not null)
                {
                    eyes.Add(eye);
                }
            }

            source = $"{items.Count} item{(items.Count == 1 ? string.Empty : "s")} in the code";
        }
        else
        {
            var eye = WatcherEyeParser.Parse(text);
            if (eye is not null)
            {
                eyes.Add(eye);
            }

            source = "the pasted card";
        }

        if (eyes.Count == 0)
        {
            PastedItemResult = $"Read {source}: no Watcher's Eye in it. "
                               + "The parser looks for the item's own name on a line of its own, then keeps "
                               + "the lines that are conditional on an aura - a rare Prismatic Jewel has none.";
            return;
        }

        var lines = new List<string> { $"Read {source}: {eyes.Count} Watcher's Eye{(eyes.Count == 1 ? string.Empty : "s")}." };

        for (var i = 0; i < eyes.Count; i++)
        {
            var eye = eyes[i];
            var level = eye.ItemLevel is int itemLevel and > 0 ? $" · iLvl {itemLevel}" : string.Empty;
            // the rolls, not the three implicits every jewel carries: "6 modifiers" is a number no
            // Watcher's Eye has ever had
            lines.Add($"Jewel {i + 1}{level} · {eye.RankedCount} modifier{(eye.RankedCount == 1 ? string.Empty : "s")}");

            foreach (var mod in eye.Mods)
            {
                var aura = mod.Aura.Length > 0 ? $" · {mod.Aura}" : " · no aura";
                var resource = mod.IsResource ? " · implicit, not ranked" : string.Empty;
                lines.Add($"   {mod.Pattern}{aura}{resource}");
            }
        }

        PastedItemResult = string.Join("\n", lines);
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
            $"Reading the top {SyncService.WatcherSampleDepth} builds of {_snapshot.Skills.Count} gems…");

        _store.AppendLog("census", "eyes: pressed");

        var progress = new Progress<SyncProgress>(OnSyncProgress);

        try
        {
            _snapshot = await _sync
                .SampleWatchersEyesAsync(_snapshot, SyncService.WatcherSampleDepth, progress, token)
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
}
