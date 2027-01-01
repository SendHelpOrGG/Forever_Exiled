using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Models;
using ForeverExiled.App.Services;

namespace ForeverExiled.App.ViewModels;

public sealed class AppVersionChange
{
    public AppVersionChange(string version, string summary)
    {
        Version = version;
        Summary = summary;
    }

    public string Version { get; }

    public string Summary { get; }
}

/// <summary>
/// Single screen view model for the desktop shell. Every screen behind the sidebar binds
/// against this instance, which keeps selection, busy state and the persisted snapshot in one
/// place. The cluster jewel screens (Lab, Meta) are two panes of one destination.
/// Split across partial files by screen.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly MetaAnalyzer _analyzer;
    private readonly AppStore _store;
    private readonly EconomyService _economy;
    private readonly AppSettings _settings;
    private List<SkillCardItem> _allSkillCards = new();

    private SnapshotDocument _snapshot = new();

    /// <summary>The stable user-facing version, independent of Git availability or commit stamping.</summary>
    public string AppVersionLabel
    {
        get
        {
            // AppInfo exposes a System.Version on Windows, which drops leading zeros (1.001 -> 1.1).
            // Pad the minor component so the label preserves the project's v1.000, v1.001 sequence.
            var version = AppInfo.Current.Version;
            var minor = version.Minor.ToString("D3", CultureInfo.InvariantCulture);
            return $"v{version.Major}.{minor}";
        }
    }

    /// <summary>The tooltip tells users that the version label opens these release notes.</summary>
    public string AppVersionTooltip => "Click to view version history · " + AppVersionLabel;

    /// <summary>Short release notes for every published app version, newest first.</summary>
    public IReadOnlyList<AppVersionChange> VersionHistory { get; } = new[]
    {
        new AppVersionChange("v1.105", "Puts Stacked Deck in the Market as a Currency item with its own Deck art."),
        new AppVersionChange("v1.104", "Adds the missing Merrick's Ducat icon to the Market catalog."),
        new AppVersionChange("v1.103", "Fixes Orb of Annulment showing as a second Orb of Scouring row by correcting seed metadata names."),
        new AppVersionChange("v1.102", "Rebuilds the page on theme change so all tabs use the new palette, and stops cropping Flips sort pills."),
        new AppVersionChange("v1.101", "Restores the 2px rightward hover shift and adds right-side clearance so controls are not cropped."),
        new AppVersionChange("v1.100", "Caches Flips card and picker rows and stops re-measuring table columns on idle refreshes to reduce lag spikes."),
        new AppVersionChange("v1.099", "Adds an Add card picker and row remove control to Divination Cards, saving the chosen cards in settings."),
        new AppVersionChange("v1.098", "Removes sideways hover shifts that cropped right edges on Economy rows and Cluster and Watcher's Eye cards."),
        new AppVersionChange("v1.097", "Uses the most recent earlier price for Divination Cards and rewards that did not trade in the latest hour."),
        new AppVersionChange("v1.096", "Fixes the spread observation list type so the project compiles."),
        new AppVersionChange("v1.095", "Uses fixed green and red colors for positive and negative trend text, sparklines, profit, and margin."),
        new AppVersionChange("v1.094", "Removes the Margin sort button from Divination Cards, leaving Profit and Volume."),
        new AppVersionChange("v1.093", "Replaces the Spread range column with exact Buy and Sell prices for each pair."),
        new AppVersionChange("v1.092", "Adds all 63 Divination Cards and prices rewards from local Faustus data, keeping ! when unavailable."),
        new AppVersionChange("v1.091", "Fixes the card reward filter pills clipping on the right by arranging them at full width."),
        new AppVersionChange("v1.090", "Adds Market-style sort pills to both Flips subtabs: cards by Profit, Margin, Volume; spreads by Range, Seen, Volume."),
        new AppVersionChange("v1.089", "Shows last known prices with a STALE marker for Market items that did not trade in the latest closed hour."),
        new AppVersionChange("v1.088", "Reworks the Divination Cards tab to the poestash layout and prices rewards already in local data."),
        new AppVersionChange("v1.087", "Adds separate Splinters and Quality Currency categories to the Market filter rail."),
        new AppVersionChange("v1.086", "Shifts the Market Prices column 25 px further left, keeping Volume in place."),
        new AppVersionChange("v1.085", "Starts the Market trend percent right after its sparkline and shifts the Prices column 15 px left."),
        new AppVersionChange("v1.084", "Gives each Economy subtab its own first-column width, so card rewards and spread pairs fit on one line."),
        new AppVersionChange("v1.083", "Enlarges the Economy Prices switch and volume orb icons to match price rows, and widens the gap after the trend column."),
        new AppVersionChange("v1.082", "Fits the Economy trend column to its text, shortens the volume column, and makes the Prices switch icon-only."),
        new AppVersionChange("v1.081", "Sizes the Economy Item column to the longest item name, not the full card row text, so the gap stays small."),
        new AppVersionChange("v1.080", "Sizes the Economy Item column to the longest name across all tabs plus pad, and adds a gap before the currency switch."),
        new AppVersionChange("v1.079", "Restores clicks and hover on the Economy panes, and sets the card count after the name with the reward in the name font."),
        new AppVersionChange("v1.078", "Left-aligns Market prices, drops the Spread approach, reworks card rows, and pre-loads Flips."),
        new AppVersionChange("v1.077", "Maps the remaining Anguish, Loathing and Zeal Essences to their correct icons."),
        new AppVersionChange("v1.076", "Adds the small hover slide and press scale to the Economy category rows and sort pills."),
        new AppVersionChange("v1.075", "Lists Market row names whose icons are missing from the local cache."),
        new AppVersionChange("v1.074", "Gives the Flips and Spread rows, and the sort pills, the same hover tint, stroke and text colour as the category rows."),
        new AppVersionChange("v1.073", "Corrects the Fragments and Threads split and restores Expedition items to Artifacts."),
        new AppVersionChange("v1.072", "Starts the Market trend and volume heads at their column edges, over the sparkline and the volume bar."),
        new AppVersionChange("v1.071", "Brings back the card lift on hover and lands it on whole screen pixels, so the text stays sharp."),
        new AppVersionChange("v1.070", "Shows cached and missing Market icon-file counts in the Economy header."),
        new AppVersionChange("v1.069", "Stops the hover lift on text cards, so the words stay sharp under the pointer."),
        new AppVersionChange("v1.068", "Keeps the palette bar full width on the picked tile and moves the tick down into the name row."),
        new AppVersionChange("v1.067", "Moves the selected-palette tick beside the palette name, clear of the swatches and the tile edge."),
        new AppVersionChange("v1.066", "Matches the Settings theme grid to the preview: equal columns, taller swatches, a tinted pick and a centred drawn tick."),
        new AppVersionChange("v1.065", "Reworks Settings with grouped sections, adds page and tooltip motion, and smooths Market row reveals."),
        new AppVersionChange("v1.064", "Adds a separate motion and UI preview page for the Settings rework and app animations."),
        new AppVersionChange("v1.063", "Removes Cross-Pair from Flips; keeps Divination Cards and Spread."),
        new AppVersionChange("v1.062", "Removes per-row animation work from Economy lists so scrolling and filtering stay smooth."),
        new AppVersionChange("v1.061", "Bounds Market row reveals and sizes the shared row template once."),
        new AppVersionChange("v1.060", "Defaults Market row motion off; users can opt in if they prefer it."),
        new AppVersionChange("v1.059", "Adds a saved Economy setting to disable Market row motion."),
        new AppVersionChange("v1.058", "Adds a Debug switch to compare Market performance without row motion."),
        new AppVersionChange("v1.057", "Logs Market filter and row-animation performance diagnostics in Debug builds."),
        new AppVersionChange("v1.056", "Batches Market filter updates to avoid per-row collection events."),
        new AppVersionChange("v1.055", "Avoids frame-by-frame Market row layout work to reduce lag."),
        new AppVersionChange("v1.054", "Keeps Market row ripple responsive by shortening layout reflow."),
        new AppVersionChange("v1.053", "Flows decoded Market rows into place with a continuous list ripple."),
        new AppVersionChange("v1.052", "Scales Market volume bars to the selected category and full track."),
        new AppVersionChange("v1.051", "Fades Market rows in only after their item icons decode."),
        new AppVersionChange("v1.049", "Removes per-hover shadows from virtualized Market rows to prevent WinUI disposal errors."),
        new AppVersionChange("v1.048", "Removes the Picker title that duplicated and clipped the selected league."),
        new AppVersionChange("v1.047", "Fixes WinUI acrylic brush initialization for a clean build."),
        new AppVersionChange("v1.046", "Restores the visible, interactive Economy league picker."),
        new AppVersionChange("v1.045", "Aligns Market headers, adds a Divine/Chaos toggle, and marks volume with Chaos Orbs."),
        new AppVersionChange("v1.044", "Blurs the app behind release notes and keeps version history current."),
        new AppVersionChange("v1.043", "Aligns Economy settings controls and standardizes their typography."),
        new AppVersionChange("v1.042", "Applies the saved palette when the Windows window first opens."),
        new AppVersionChange("v1.041", "Fixes Watcher's Eye button corner-radius parsing."),
        new AppVersionChange("v1.040", "Adds repository rules for automatic commits and pushes."),
        new AppVersionChange("v1.039", "Removes Economy header bars, aligns columns, and fixes jewel-card shadow scaling."),
        new AppVersionChange("v1.038", "Enlarges the Watcher's Eyes and Cluster Jewels interfaces by 15%."),
        new AppVersionChange("v1.037", "Reduces palette shading so tab background artwork stays visible."),
        new AppVersionChange("v1.036", "Adds the new Rare Items background artwork."),
        new AppVersionChange("v1.035", "Refreshes the Settings, Flasks, and Economy background artwork."),
        new AppVersionChange("v1.034", "Centers the Economy snapshot action to match the Settings segment controls."),
        new AppVersionChange("v1.033", "Scales Economy controls and typography without enlarging the tab viewport."),
        new AppVersionChange("v1.032", "Pins the enlarged Economy viewport to the full tab area."),
        new AppVersionChange("v1.031", "Fits the enlarged Economy tab to its viewport without clipping."),
        new AppVersionChange("v1.030", "Removes Market row outlines and enlarges the Economy interface by 15%."),
        new AppVersionChange("v1.029", "Wraps Flips entity labels to prevent overlap across columns."),
        new AppVersionChange("v1.028", "Adds catalog-backed icons to item entities across all three Economy Flips subtabs."),
        new AppVersionChange("v1.021", "Adds Fragment art, fixes a Tattoo icon and market categories, and removes Other stackables."),
        new AppVersionChange("v1.020", "Adds representative item icons to Economy market categories."),
        new AppVersionChange("v1.015", "Classifies all oils under Oils and restores catalog-backed icons for missing market rows."),
        new AppVersionChange("v1.014", "Maps 349 Faustus aliases, refreshes expired schedules, and leaves two conflicting IDs unmapped."),
        new AppVersionChange("v1.013", "Opens the Economy snapshot explicitly in Windows Notepad, not the default .json app."),
        new AppVersionChange("v1.012", "Opens the Economy snapshot with the default JSON app when Notepad++ is not installed, and falls back to its folder."),
        new AppVersionChange("v1.011", "Maps Faustus currency and tattoo IDs to verified catalog names and icons, including the distinct Veiled Orb metadata."),
        new AppVersionChange("v1.010", "Maps Faustus IDs for Mirror Shard, Refracting Fog, and Runegraft of the Warp to their catalog names and icons."),
        new AppVersionChange("v1.009", "Uses PoE's shared InventoryIcon for every divination card."),
        new AppVersionChange("v1.008", "Made the app version clickable and added this release-history popup."),
        new AppVersionChange("v1.007", "Refreshes the Economy item catalog and rebuilds saved rows after catalog updates."),
        new AppVersionChange("v1.006", "Accepts PoE generated CDN icons and improves Essence metadata matching."),
        new AppVersionChange("v1.005", "Opens the Economy snapshot with Notepad++ when available; otherwise opens its data folder."),
        new AppVersionChange("v1.004", "Restyled the Economy snapshot OPEN action to match the Settings controls."),
        new AppVersionChange("v1.003", "Increased Market row height for easier scanning."),
        new AppVersionChange("v1.002", "Added a direct OPEN action for the Economy prices snapshot."),
        new AppVersionChange("v1.001", "Added a stable, zero-padded version label to the top bar."),
        new AppVersionChange("v1.000", "Initial stable baseline with the build-analysis tools and Faustus Economy market/flip view."),
    };

    [ObservableProperty]
    private bool _isVersionHistoryVisible;

    [RelayCommand]
    private void ShowVersionHistory() => IsVersionHistoryVisible = true;

    [RelayCommand]
    private void CloseVersionHistory() => IsVersionHistoryVisible = false;

    /// <summary>
    /// One line to the debugger's output. Every message the app emits is prefixed with the same tag so
    /// a single filter in the Output window isolates the app's trail from the framework's - and the
    /// trail is the point: a card that quietly picks the wrong bench looks identical to one that never
    /// asked, and only the decision line tells them apart. Debug.WriteLine is compiled out of a release
    /// build by itself.
    /// </summary>
    private static void Trace(string message) => Debug.WriteLine("[forever-exiled] " + message);
    private MetaAnalysis _analysis = new();
    private bool _initialized;

    public MainViewModel(MetaAnalyzer analyzer, AppStore store, EconomyService economy)
    {
        _analyzer = analyzer;
        _store = store;
        _economy = economy;
        _settings = _store.LoadSettings();
        ShowUniqueJewels = _settings.ShowUniqueJewels;
        SettingsAnimateMarketRows = _settings.AnimateMarketRows;
        MarketRowMotionOptions.AnimationsEnabled = _settings.AnimateMarketRows;

        // one destination per screen. The cluster jewel screens are panes inside the first
        // destination, switched by the pills above them, not separate sidebar rows.
        ToolNavItems = new ObservableCollection<NavItem>
        {
            new(string.Empty, "cluster_medium.png", "Cluster Jewels", AppTab.ClusterJewels, SelectTab),
            new(string.Empty, "nav_eye.png", "Watcher's Eyes", AppTab.WatchersEyes, SelectTab),
            new(string.Empty, "nav_coin.png", "Economy", AppTab.Economy, SelectTab),
        };

        // the screens that do not exist yet still open, onto a page that says what will live there
        PlannedNavItems = new ObservableCollection<NavItem>
        {
            new(string.Empty, "nav_ring.png", "Rare Items", AppTab.RareItems, SelectTab, "SOON"),
            new(string.Empty, "nav_flask.png", "Flasks", AppTab.Flasks, SelectTab, "SOON"),
        };

        SettingsNavItems = new ObservableCollection<NavItem>
        {
            new("\uE713", string.Empty, "Settings", AppTab.Settings, SelectTab) { HasSeparator = true },
        };

        // the bar across the top of the frame: every destination, in the order the study draws them,
        // with Settings last. One collection, so the tab row is data rather than six copies of it.
        TabItems = new ObservableCollection<NavItem>(ToolNavItems.Concat(PlannedNavItems).Concat(SettingsNavItems));

        PanePills = new ObservableCollection<PillItem>
        {
            new("Lab", "LAB", string.Empty, SelectPanePill),
            new("Meta", "META", string.Empty, SelectPanePill),
        };

        // ActivePane starts on Lab, so the change handler never runs for it: mark the pill here
        PanePills[0].IsSelected = true;

        SizePills = new ObservableCollection<PillItem>
        {
            // the study opens the row with an All chip: the four sizes are a filter, not a mode
            new("All", "ALL", string.Empty, SelectSizePill),
            new("Large", "LARGE", string.Empty, SelectSizePill),
            new("Medium", "MEDIUM", string.Empty, SelectSizePill),
            new("Small", "SMALL", string.Empty, SelectSizePill),
        };

        SortPills = new ObservableCollection<PillItem>
        {
            new("Dps", "BY DPS", string.Empty, SelectSortPill),
            new("Popularity", "BY POPULARITY", string.Empty, SelectSortPill),
        };

        BuildPillCollections();
        BuildThemeOptions();
        InitializeEconomyBindings();
        SelectTab(AppTab.ClusterJewels);
    }

    /// <summary>Sidebar rows: the one destination that has a screen behind it today.</summary>
    public ObservableCollection<NavItem> TabItems { get; }

    public ObservableCollection<NavItem> ToolNavItems { get; }

    /// <summary>Sidebar rows for the features still to be built, marked SOON.</summary>
    public ObservableCollection<NavItem> PlannedNavItems { get; }

    /// <summary>The settings row, pinned to the foot of the sidebar.</summary>
    public ObservableCollection<NavItem> SettingsNavItems { get; }

    /// <summary>Lab / Meta — the two panes of the Cluster Jewels tab.</summary>
    public ObservableCollection<PillItem> PanePills { get; }

    /// <summary>
    /// The skill rail's rows, replaced in one assignment per filter change. Each row is a gem
    /// image, a class portrait and a DPS bar; adding them one at a time re-laid-out the whole
    /// rail per row, which made typing in the skill filter stutter.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<SkillCardItem> _skills = Array.Empty<SkillCardItem>();

    /// <summary>
    /// The combination cards on screen. One collection that keeps its rows for the life of the
    /// screen: assigning a fresh list made the stack destroy every card view and build it again, and
    /// a card is a heavy template (two images, eight labels, chips, tags, a bar) — thirteen of them
    /// rebuilt is the hitch felt when a fat size tab opens. The rows are re-pointed at the new
    /// combinations instead (ComboItem.Apply) and only the tail is added or dropped, so the stack
    /// lays out against views it already has. The old plain list avoided ten layout passes per add;
    /// this avoids ten rebuilt cards per click.
    /// </summary>
    public ObservableCollection<ComboItem> Combos { get; } = new();

    public ObservableCollection<PillItem> SizePills { get; }

    /// <summary>Per-size adoption of the selected skill, shown in the rail card.</summary>
    /// <summary>Crafting routes for the combination selected in the list.</summary>
    public ObservableCollection<CraftRouteItem> CraftRoutes { get; } = new();

    /// <summary>The tags the notables being priced are gated by, shown above the routes.</summary>
    public ObservableCollection<TagChipItem> CraftTags { get; } = new();

    public ObservableCollection<PillItem> SortPills { get; }

    public ObservableCollection<PillItem> DepthPills { get; } = new();

    public ObservableCollection<PillItem> PopularityPills { get; } = new();

    /// <summary>The active palette, written out beside the picker.</summary>
    [ObservableProperty]
    private string _settingsThemeText = string.Empty;

    /// <summary>The appearance picker: every palette the app can wear, in the study's order.</summary>
    public ObservableCollection<ThemeOptionItem> ThemeOptions { get; } = new();

    public ObservableCollection<StatCardItem> StatCards { get; } = new();

    public ObservableCollection<LeaderItem> TopNotables { get; } = new();

    /// <summary>Whether anything is ranked: a skill with no cluster data has no notables, and a
    /// header over an empty list reads as a panel that failed to load.</summary>
    [ObservableProperty]
    private bool _hasTopNotables = true;

    /// <summary>"of the 5 builds wearing a medium cluster jewel" — what the ranking's shares are of.</summary>
    [ObservableProperty]
    private string _notablesScopeText = string.Empty;

    /// <summary>
    /// The whole gem's ranking, the way the study's passives card draws it: every size together and
    /// none of the size chips involved, so it answers "what do this gem's builds run" rather than
    /// "...on a medium jewel". Sits under the chip-scoped ranking it does not replace.
    /// </summary>
    public ObservableCollection<LeaderItem> AllNotables { get; } = new();

    [ObservableProperty]
    private bool _hasAllNotables;

    /// <summary>"MOST USED NOTABLES (ALL MOLTEN STRIKE OF THE ZENITH BUILDS)".</summary>
    [ObservableProperty]
    private string _allNotablesTitle = string.Empty;

    /// <summary>"of the 12 builds wearing a cluster jewel" — the whole gem's bench, said out loud.</summary>
    [ObservableProperty]
    private string _allNotablesScopeText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ComboItem> _topCombos = Array.Empty<ComboItem>();

    // ------------------------------------------------------------------ header

    /// <summary>The document's own version, printed in the footer; the app bar carries the app version.</summary>
    [ObservableProperty]
    private string _snapshotText = string.Empty;

    /// <summary>
    /// Whether the document is a sample. The app bar shows the stable app version; screens and the
    /// footer identify sample data where relevant.
    /// </summary>
    [ObservableProperty]
    private bool _isSampleData = true;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasStatusMessage;

    partial void OnStatusMessageChanged(string value)
    {
        HasStatusMessage = !string.IsNullOrWhiteSpace(value);

        // the footer's right run carries the last thing the app said, so it moves with it
        UpdateFooters();
    }

    /// <summary>A short confirmation shown over the frame, such as "Settings saved".</summary>
    [ObservableProperty]
    private string _toastMessage = string.Empty;

    [ObservableProperty]
    private bool _isToastVisible;

    private CancellationTokenSource? _toastCancellation;

    /// <summary>Shows a short confirmation and hides it again after a moment.</summary>
    public void ShowToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _toastCancellation = cancellation;
        _ = HideToastLaterAsync(cancellation);
    }

    private async Task HideToastLaterAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(2400, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ReferenceEquals(_toastCancellation, cancellation))
            {
                IsToastVisible = false;
            }
        });
    }

    /// <summary>
    /// Empty unless the app's own typeface failed to reach the build — in which case the footer
    /// says so, because a font that silently did not ship looks like a design mistake and not like
    /// a missing file. See <see cref="Diagnostics.FontProbe"/>.
    /// </summary>
    [ObservableProperty]
    private string _fontNote = string.Empty;

    partial void OnFontNoteChanged(string value) => UpdateFooters();

    // ------------------------------------------------------------ cluster lab

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private SkillCardItem? _selectedSkill;

    [ObservableProperty]
    private string _selectedSkillName = "Select a skill";

    /// <summary>
    /// One chip per class that plays the selected skill, best first (the study prints three).
    /// This used to be a single string plus one portrait, which is how the row came to show one
    /// chip made of the top class and a blank pill whenever that class had no portrait.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<SkillClassChip> _selectedSkillClassChips = Array.Empty<SkillClassChip>();

    public bool HasSelectedSkillClassChips => SelectedSkillClassChips.Count > 0;

    partial void OnSelectedSkillClassChipsChanged(IReadOnlyList<SkillClassChip> value) =>
        OnPropertyChanged(nameof(HasSelectedSkillClassChips));

    [ObservableProperty]
    private string _selectedSkillGemImage = string.Empty;

    [ObservableProperty]
    private bool _hasSelectedSkillGemImage;

    [ObservableProperty]
    private string _selectedSkillPopularity = string.Empty;

    [ObservableProperty]
    private string _selectedSkillBuilds = string.Empty;

    [ObservableProperty]
    private string _selectedSkillAverageDps = string.Empty;

    [ObservableProperty]
    private string _selectedSkillPeakDps = string.Empty;

    [ObservableProperty]
    private string _selectedSkillSampleText = string.Empty;

    /// <summary>
    /// The gem's own tags, in the game's order — Cold · Spell · Channelling · AoE — from the table
    /// in GemTags. Empty when the table does not know the gem, which is what the line falls back to.
    /// </summary>
    [ObservableProperty]
    private string _selectedSkillTags = string.Empty;

    /// <summary>
    /// The study's byline: the damage type, then the tags. "LIGHTNING damage · Attack · Melee ·
    /// Strike · Duration · Lightning · Chaining" — the study draws exactly this line under the
    /// title, and the sample counts moved to the BUILDS tooltip so the tags could have their place.
    /// </summary>
    [ObservableProperty]
    private string _selectedSkillSubLine = string.Empty;

    [ObservableProperty]
    private Color _selectedSkillAccent = Colors.Gray;

    [ObservableProperty]
    private ClusterSize _currentSize = ClusterSize.Medium;

    /// <summary>True while the All chip is the one chosen: the list then folds every size together.</summary>
    [ObservableProperty]
    private bool _showAllSizes;

    /// <summary>
    /// The gem picks in the inspector: the selected skill first, then the next most-tracked ones. The
    /// study draws one row of eight — the whole rail wrapped onto three rows and clipped the third.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<SkillCardItem> _pickSkills = Array.Empty<SkillCardItem>();

    [ObservableProperty]
    private string _comboHeaderText = string.Empty;

    [ObservableProperty]
    private string _comboHintText = string.Empty;

    

    [ObservableProperty]
    private string _craftTargetText = string.Empty;

    [ObservableProperty]
    private string _craftLevelText = string.Empty;

    /// <summary>The pool the odds are measured against, so the numbers can be checked.</summary>
    [ObservableProperty]
    private string _craftPoolText = string.Empty;

    /// <summary>What the same craft costs on an iLvl 86 base, the level other calculators price.</summary>
    [ObservableProperty]
    private string _craftEndgameText = string.Empty;

    [ObservableProperty]
    private bool _hasCombos;

    [ObservableProperty]
    private bool _showComboEmptyState = true;

    [ObservableProperty]
    private string _comboEmptyTitle = string.Empty;

    [ObservableProperty]
    private string _comboEmptyMessage = string.Empty;


    [ObservableProperty]
    private string _globalLeaderLabel = string.Empty;

    [ObservableProperty]
    private string _globalLeaderValue = string.Empty;

    [ObservableProperty]
    private string _globalLeaderCaption = string.Empty;

    [ObservableProperty]
    private string _globalLeaderBuild = string.Empty;

    [ObservableProperty]
    private string _coverageText = string.Empty;

    [ObservableProperty]
    private double _coveragePercent;

    [ObservableProperty]
    private double _coverageProgress;

    [ObservableProperty]
    private string _sampledBuildsText = string.Empty;

    [ObservableProperty]
    private string _jewelsText = string.Empty;

    [ObservableProperty]
    private string _combosText = string.Empty;

    // ---------------------------------------------------------------- settings

    [ObservableProperty]
    private string _cacheSizeText = string.Empty;

    [ObservableProperty]
    private string _dataFolderText = string.Empty;

    [ObservableProperty]
    private string _settingsSampleDepthText = string.Empty;

    [ObservableProperty]
    private string _settingsPopularityText = string.Empty;

    // ------------------------------------------------------------------- tabs

    [ObservableProperty]
    private AppTab _activeTab = AppTab.ClusterJewels;

    partial void OnActiveTabChanged(AppTab value)
    {
        OnPropertyChanged(nameof(IsClusterJewelsActive));
        OnPropertyChanged(nameof(IsWatchersEyesActive));
        OnPropertyChanged(nameof(IsEconomyActive));
        OnPropertyChanged(nameof(IsSettingsActive));
        OnPropertyChanged(nameof(IsPlannedTabActive));
        OnPropertyChanged(nameof(FooterCountsText));
        OnPropertyChanged(nameof(ActivePlate));
        ApplyShellCopy();
    }

    public void SelectTab(AppTab tab)
    {
        ActiveTab = tab;
        foreach (var item in ToolNavItems.Concat(PlannedNavItems).Concat(SettingsNavItems))
        {
            item.IsSelected = item.Tab == tab;
        }

        if (tab == AppTab.Settings)
        {
            SettingsContactEmail = _settings.ContactEmail;
            RefreshSettingsSurface();
            RefreshEconomySettingsSurface();
            BeginSettingsDraft();
        }

        // the eye screen is built from the document, so arriving at it is enough to have it right -
        // it is a second reading of the same characters the cluster tab counted
        if (tab == AppTab.WatchersEyes)
        {
            RebuildEyes();
        }
    }

    // -------------------------------------------------------------- lifecycle

    [RelayCommand]
    public Task InitializeAsync()
    {
        if (_initialized)
        {
            return Task.CompletedTask;
        }

        _initialized = true;

        // The same explicit display version shown in the app bar is logged at startup; it does not
        // depend on whether this build environment can read Git metadata.
        _store.AppendLog("build", $"{AppVersionTooltip} from {AppContext.BaseDirectory}");
        Trace($"{AppVersionTooltip} from {AppContext.BaseDirectory}");

        // Build analysis still starts from the bundled sample and does not block on the network.
        // The economy service independently reads its JSON cache immediately, then refreshes GGG's
        // public Faustus digest in the background.
        _snapshot = SampleData.LoadCopy();
        Trace($"snapshot: bundled sample, {_snapshot.Skills.Count} skills, " +
              $"{_snapshot.Characters.Count} characters");
        Publish();
        StatusMessage = "Build sample loaded. Economy prices use Faustus hourly data.";
        _economy.Initialize(_settings);

        return Task.CompletedTask;
    }

    // --------------------------------------------------------------- publishing

    private void Publish()
    {
        var previousName = SelectedSkill?.Stat.Name;

        // a new analysis means new combination objects: prices worked out for the old ones
        // cannot be reused
        _routeCache.Clear();

        _analysis = _analyzer.Analyze(_snapshot, _settings.MinPopularityPercent);
        IsSampleData = _snapshot.IsSample;

        RebuildSkillRail(previousName);
        RebuildMetaView();
        RebuildEyes();
        UpdateHeader();
        RefreshSettingsSurface();
    }

    /// <summary>
    /// The one thing the document says about itself that the chrome still prints: the version it was
    /// stamped with, in the footer. Nothing here describes a fetch, because the app makes none - and
    /// nothing here describes a failure to fetch either: a document with no builds on its skills is a
    /// document the screens say is empty, not an error to banner over.
    /// </summary>
    private void UpdateHeader()
    {
        IsSampleData = _snapshot.IsSample;

        SnapshotText = _snapshot.SnapshotVersion.Length > 0
            ? _snapshot.SnapshotVersion
            : "no version";
    }
}
