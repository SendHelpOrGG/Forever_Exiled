using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// Single screen view model for the desktop shell. Every screen behind the sidebar binds
/// against this instance, which keeps selection, busy state and the persisted snapshot in one
/// place. The cluster jewel screens (Lab, Meta, Ladder) are three panes of one destination.
/// Split across partial files by screen.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly MetaAnalyzer _analyzer;
    private readonly AppStore _store;
    private readonly AppSettings _settings;
    private List<SkillCardItem> _allSkillCards = new();

    private SnapshotDocument _snapshot = new();

    /// <summary>Which build is running, in the bar beside Settings. Same text as the log's first line.</summary>
    /// <summary>
    /// The pipeline number first: the checked-in commit stamps the tree one commit before the one that
    /// carries it, by construction, so it can never name the build it is in — but this number is bumped
    /// by hand with the code, and "is this build new enough" is answered by reading one integer.
    /// </summary>
    public string BuildStampText =>
        $"BUILD b{BuildInfo.Build} · p{BuildInfo.PipelineVersion} · " +
        $"{BuildInfo.Commit} · {BuildInfo.Built}";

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

    public MainViewModel(MetaAnalyzer analyzer, AppStore store)
    {
        _analyzer = analyzer;
        _store = store;
        _settings = _store.LoadSettings();
        ShowUniqueJewels = _settings.ShowUniqueJewels;

        // one destination per screen. The cluster jewel screens are panes inside the first
        // destination, switched by the pills above them, not separate sidebar rows.
        ToolNavItems = new ObservableCollection<NavItem>
        {
            new(string.Empty, "cluster_medium.png", "Cluster Jewels", AppTab.ClusterJewels, SelectTab),
            new(string.Empty, "nav_eye.png", "Watcher's Eyes", AppTab.WatchersEyes, SelectTab),
        };

        // the screens that do not exist yet still open, onto a page that says what will live there
        PlannedNavItems = new ObservableCollection<NavItem>
        {
            new(string.Empty, "nav_ring.png", "Rare Items", AppTab.RareItems, SelectTab, "SOON"),
            new(string.Empty, "nav_flask.png", "Flasks", AppTab.Flasks, SelectTab, "SOON"),
            new(string.Empty, "nav_coin.png", "Economy", AppTab.Economy, SelectTab, "SOON"),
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
            new("Ladder", "LADDER", string.Empty, SelectPanePill),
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
        SelectTab(AppTab.ClusterJewels);
    }

    /// <summary>Sidebar rows: the one destination that has a screen behind it today.</summary>
    public ObservableCollection<NavItem> TabItems { get; }

    public ObservableCollection<NavItem> ToolNavItems { get; }

    /// <summary>Sidebar rows for the features still to be built, marked SOON.</summary>
    public ObservableCollection<NavItem> PlannedNavItems { get; }

    /// <summary>The settings row, pinned to the foot of the sidebar.</summary>
    public ObservableCollection<NavItem> SettingsNavItems { get; }

    /// <summary>Lab / Meta / Ladder — the three panes of the Cluster Jewels tab.</summary>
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
    /// The whole gem's ranking, the way poe.ninja draws its passives card: every size together and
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

    /// <summary>
    /// The ladder rows on screen. A plain list, replaced in one assignment per filter change:
    /// with an ObservableCollection the view re-lays out once per added row, which is O(n^2)
    /// over a few hundred rows and is exactly what made this tab feel stuck.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<BuildItem> _ladderItems = Array.Empty<BuildItem>();

    // ------------------------------------------------------------------ header

    [ObservableProperty]
    private string _leagueName = "Sample";

    [ObservableProperty]
    private string _snapshotText = string.Empty;

    [ObservableProperty]
    private bool _hasLadderWarning;

    [ObservableProperty]
    private string _ladderWarningText = string.Empty;

    [ObservableProperty]
    private string _dataSourceText = "SAMPLE DATA";

    [ObservableProperty]
    private bool _isSampleData = true;

    [ObservableProperty]
    private Color _dataSourceColor = Palette.Warning;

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

    // ------------------------------------------------------------------ ladder

    [ObservableProperty]
    private string _ladderFilter = string.Empty;

    [ObservableProperty]
    private string _ladderSummary = string.Empty;

    // ---------------------------------------------------------------- settings

    [ObservableProperty]
    private string _cacheSizeText = string.Empty;

    [ObservableProperty]
    private string _dataFolderText = string.Empty;

    [ObservableProperty]
    private string _settingsSampleDepthText = string.Empty;

    [ObservableProperty]
    private string _settingsPopularityText = string.Empty;

    [ObservableProperty]
    private string _lastError = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    // ------------------------------------------------------------------- tabs

    [ObservableProperty]
    private AppTab _activeTab = AppTab.ClusterJewels;

    partial void OnActiveTabChanged(AppTab value)
    {
        OnPropertyChanged(nameof(IsClusterJewelsActive));
        OnPropertyChanged(nameof(IsWatchersEyesActive));
        OnPropertyChanged(nameof(IsSettingsActive));
        OnPropertyChanged(nameof(IsPlannedTabActive));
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
            RefreshSettingsSurface();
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

        // both halves, because the app and the core are separate assemblies and this bug has been a
        // stale core under a fresh app three times now
        _store.AppendLog("census", $"build: {BuildStampText} from {AppContext.BaseDirectory}");
        var core = typeof(MetaAnalyzer).Assembly;
        Trace($"build: {BuildStampText} from {AppContext.BaseDirectory}; " +
              $"core {ForeverExiled.Core.CommitStamp.Head} " +
              $"{(File.Exists(core.Location) ? File.GetLastWriteTime(core.Location).ToString("yyyy-MM-dd HH:mm") : "unknown")}");

        // The app's one source is the bundled sample document. There is no crawl behind it and no
        // network call on this path: the screens are laid out against a fixed document so the shape of
        // every table is decided before the data source that will fill it exists.
        _snapshot = SampleData.LoadCopy();
        Trace($"snapshot: bundled sample, {_snapshot.Skills.Count} skills, " +
              $"{_snapshot.Characters.Count} characters");
        Publish();
        StatusMessage = "Demo data. Every table is drawn from the bundled sample document; nothing is fetched.";

        return Task.CompletedTask;
    }

    // --------------------------------------------------------------- publishing

    /// <summary>Version, pipeline revision and build time - see <see cref="BuildInfo"/>.</summary>
    public string BuildLabel => BuildInfo.Label;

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
    /// The header's three facts: the league the document came from, the badge that says the document is
    /// a sample, and whatever the sample has to admit about itself. Nothing here describes a fetch,
    /// because the app makes none.
    /// </summary>
    private void UpdateHeader()
    {
        LeagueName = _snapshot.LeagueName.Length > 0 ? _snapshot.LeagueName : "Sample";
        IsSampleData = _snapshot.IsSample;
        DataSourceText = "SAMPLE DATA";
        DataSourceColor = ThemeManager.ColorOf("Warning");

        SnapshotText = _snapshot.SnapshotVersion.Length > 0
            ? "sample " + _snapshot.SnapshotVersion
            : "sample document";

        // A document with skills but no builds on them would leave the lab looking broken for no
        // stated reason, so the strip above the content says which half is missing. It no longer
        // offers a button to fix it: the tables are what the bundled document says they are.
        var ladderEmpty = _snapshot.Skills.Count > 0 &&
                          _snapshot.Skills.All(skill => skill.TopBuilds.Count == 0);

        var ladderDpsMissing = _snapshot.Skills.Count > 0 &&
                               _snapshot.Skills.All(skill => skill.TopBuilds.All(build => build.Dps <= 0)) &&
                               _snapshot.Skills.Any(skill => skill.TopBuilds.Count > 0);

        HasLadderWarning = _snapshot.HasLadderWarning || ladderEmpty || ladderDpsMissing;

        LadderWarningText = _snapshot.HasLadderWarning
            ? _snapshot.LadderWarning
            : ladderEmpty
                ? "This sample document carries no builds for its skills, so no cluster combination can "
                  + "be counted from it."
                : ladderDpsMissing
                    ? "The sample document's builds carry no DPS, so nothing here is ranked by damage."
                    : string.Empty;
    }
}
