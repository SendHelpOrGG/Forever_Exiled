using System.Collections.ObjectModel;
using System.Diagnostics;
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
/// Single screen view model for the desktop shell. Every screen behind the sidebar binds
/// against this instance, which keeps selection, busy state and the persisted snapshot in one
/// place. The cluster jewel screens (Lab, Meta, Ladder) are three panes of one destination.
/// Split across partial files by screen.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly SyncService _sync;
    private readonly MetaAnalyzer _analyzer;
    private readonly SnapshotStore _store;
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
    private CancellationTokenSource? _cancellation;
    private LeagueInfo? _currentLeague;

    /// <summary>
    /// Gems whose ladder census has already been asked for, so clicking down the rail is one request
    /// per gem and not one per click.
    /// </summary>
    private readonly HashSet<string> _ladderAsked = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public MainViewModel(SyncService sync, MetaAnalyzer analyzer, SnapshotStore store)
    {
        _sync = sync;
        _analyzer = analyzer;
        _store = store;
        _settings = _store.LoadSettings();
        ShowUniqueJewels = _settings.ShowUniqueJewels;
        var pace = TimeSpan.FromSeconds(Math.Clamp(_settings.PacingSeconds, 2, 60));
        _sync.Client.Pacer.Interval = pace;
        _sync.Client.Pacer.Floor = pace;
        _sync.Client.DumpDirectory = System.IO.Path.Combine(_store.Root, "diagnostics");

        // a crawl spends most of its time waiting on the server; say what it is waiting for - and put
        // the same line in the debugger's output, because a message that only ever lives in a status
        // strip is gone before it can be read, and the interesting ones are the ones that arrive while
        // nobody is watching the strip (Debug.WriteLine is compiled out of a release build by itself)
        _sync.Client.Log = message =>
        {
            BusyDetail = message;
            Debug.WriteLine($"[forever-exiled] {message}");
            // and to a file: the Output window scrolls, and a paste that starts halfway through a
            // sequence of log lines reads as a missing step rather than as an excerpt
            _store.AppendLog("census", message);
        };
        _sync.Client.Pacer.Waiting += (_, wait) =>
        {
            if (wait.TotalSeconds >= 2)
            {
                BusyDetail = $"waiting {wait.TotalSeconds:0}s for poe.ninja";
            }
        };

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

    public ObservableCollection<PillItem> PacingPills { get; } = new();

    /// <summary>Quick (one ladder request) or full (one request per skill) grading.</summary>
    public ObservableCollection<PillItem> GradingPills { get; } = new();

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

    public ObservableCollection<string> LeagueNames { get; } = new();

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
    private string _lastSyncText = string.Empty;

    [ObservableProperty]
    private Color _dataSourceColor = Palette.Warning;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasStatusMessage;

    // ------------------------------------------------------------------- busy

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyTitle = string.Empty;

    [ObservableProperty]
    private string _busyMessage = string.Empty;

    /// <summary>The client's last log line or pacer wait, shown under the busy message.</summary>
    [ObservableProperty]
    private string _busyDetail = string.Empty;

    [ObservableProperty]
    private double _busyFraction;

    /// <summary>
    /// The same progress as <see cref="BusyFraction"/>, as the 0-100 the width converter speaks.
    /// The bar was bound to the fraction with a converter that reads percents, so every read of a
    /// census set it to 3.8 and clamped it to the 3px floor - a bar that says 82% and never moves.
    /// </summary>
    [ObservableProperty]
    private double _busyPercent;

    [ObservableProperty]
    private string _busyPercentText = string.Empty;

    public bool IsNotBusy => !IsBusy;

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
    private bool _canAnalyze;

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

    [ObservableProperty]
    private string _leaguesText = string.Empty;

    // ------------------------------------------------------------------ ladder

    [ObservableProperty]
    private string _ladderFilter = string.Empty;

    [ObservableProperty]
    private string _ladderSummary = string.Empty;

    // ---------------------------------------------------------------- settings

    [ObservableProperty]
    private string _selectedLeagueName = string.Empty;

    [ObservableProperty]
    private string _cacheSizeText = string.Empty;

    [ObservableProperty]
    private string _dataFolderText = string.Empty;

    [ObservableProperty]
    private string _settingsSampleDepthText = string.Empty;

    [ObservableProperty]
    private string _settingsGradingText = string.Empty;

    [ObservableProperty]
    private string _settingsPacingText = string.Empty;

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

        // the eye screen is built from the snapshot, so arriving at it is enough to have it right -
        // and this is where a sync that read characters for cluster jewels shows what those same
        // pages carried in their tooltips
        if (tab == AppTab.WatchersEyes)
        {
            RebuildEyes();
        }
    }

    // -------------------------------------------------------------- lifecycle

    [RelayCommand]
    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        // both halves, because the app and the core are separate assemblies and this bug has been a
        // stale core under a fresh app three times now
        _store.AppendLog("census", $"build: {BuildStampText} from {AppContext.BaseDirectory}");
        var core = typeof(ForeverExiled.Core.Analysis.SyncService).Assembly;
        Trace($"build: {BuildStampText} from {AppContext.BaseDirectory}; " +
              $"core {ForeverExiled.Core.CommitStamp.Head} " +
              $"{(File.Exists(core.Location) ? File.GetLastWriteTime(core.Location).ToString("yyyy-MM-dd HH:mm") : "unknown")}");

        var cached = _store.LoadSnapshot(_settings.LeagueUrl);
        if (cached is { Skills.Count: > 0 })
        {
            _snapshot = cached;
            Trace($"snapshot: {cached.SnapshotName} {cached.SnapshotVersion} " +
                  $"(version of {cached.LeagueUrl}), {cached.Skills.Count} skills, " +
                  $"{cached.Skills.Count(skill => skill.HasLadderNotables)} carrying ladder notables");
            Publish();
            StatusMessage = "Cached snapshot loaded. Press Sync to refresh from poe.ninja.";
        }
        else
        {
            _snapshot = SampleData.LoadCopy();
            _settings.LeagueUrl = _snapshot.LeagueUrl;
            Trace("snapshot: bundled demo data - the census is never asked for in the demo");
            Publish();
            StatusMessage = "Showing the bundled demo snapshot: skill shares, DPS and character names are generated for the demo, not scraped. Press Sync to pull the real ladder.";
        }

        await RefreshLeaguesSilentlyAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;
        BeginBusy("SYNCING LADDER", "Contacting poe.ninja…");
        ClearError();

        // the button and the work are different things, and a run that never starts reads exactly like
        // one that fails instantly: this line is the difference
        _store.AppendLog("census", $"sync: pressed, league {_settings.LeagueUrl}");

        var progress = new Progress<SyncProgress>(OnSyncProgress);

        try
        {
            var index = await _sync.GetLeaguesAsync(token).ConfigureAwait(true);
            ApplyLeagues(index);

            var league = index.BuildLeagues.FirstOrDefault(l =>
                             string.Equals(l.Url, _settings.LeagueUrl, StringComparison.OrdinalIgnoreCase))
                         ?? index.BuildLeagues.FirstOrDefault();

            if (league is null)
            {
                throw new PoeDataException("poe.ninja listed no PoE 1 build leagues. Try again in a minute.");
            }

            _currentLeague = league;
            _settings.LeagueUrl = league.Url;
            _store.SaveSettings(_settings);

            _snapshot = await _sync.RefreshLadderAsync(league, _settings, progress, token).ConfigureAwait(true);
            Publish();

            StatusMessage = _snapshot.HasLadderWarning
                ? _snapshot.LadderWarning
                : $"{_snapshot.Skills.Count} skills graded, from the {DpsFormatter.Percent(_settings.MinPopularityPercent)} popularity floor up, sorted by popularity.";

            // the ladder is only half the data, and asking for a second click to fetch the
            // other half is a design mistake: sync means sync
            var sampleNames = _snapshot.Skills.Select(skill => skill.Name).ToList();
            if (!_snapshot.IsSample && sampleNames.Count > 0)
            {
                BeginBusy(
                    "SAMPLING CHARACTERS",
                    $"Reading the top {_settings.SampleDepth} builds of {sampleNames.Count} skills…");

                _snapshot = await _sync
                    .SampleManyAsync(_snapshot, sampleNames, _settings.SampleDepth, progress, token)
                    .ConfigureAwait(true);

                Publish();

                if (_sync.LastSamplingError.Length > 0)
                {
                    LastError = _sync.LastSamplingError;
                    HasError = true;
                    StatusMessage = LastError;
                }
                else
                {
                    // the same figure the per-skill badges add up to, not every character ever read:
                    // a count taken from the snapshot instead of the tracked sets is one more number
                    // that fails to add up beside the others
                    StatusMessage =
                        $"{_analysis.Global.CharactersSampled} characters sampled across {_snapshot.Skills.Count} skills " +
                        $"— top {_settings.SampleDepth} builds each.";
                }
            }
        }
        catch (OperationCanceledException)
        {
            _store.AppendLog("census", "sync: cancelled");
            StatusMessage = "Sync cancelled. Whatever was sampled is saved.";
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException or TimeoutException or JsonException or InvalidOperationException)
        {
            _store.AppendLog("census", $"sync: failed - {ex.GetType().Name}: {ex.Message}");
            ReportError("Sync failed", ex);
        }
        finally
        {
            EndBusy();
            _cancellation?.Dispose();
            _cancellation = null;
        }

    }

    [RelayCommand]
    private void CancelBusy() => _cancellation?.Cancel();

    private async Task RefreshLeaguesSilentlyAsync()
    {
        try
        {
            var index = await _sync.GetLeaguesAsync(CancellationToken.None).ConfigureAwait(true);
            ApplyLeagues(index);
            _currentLeague = index.BuildLeagues.FirstOrDefault(l =>
                string.Equals(l.Url, _settings.LeagueUrl, StringComparison.OrdinalIgnoreCase));
            if (_currentLeague is not null && LeagueNames.Contains(_currentLeague.Name))
            {
                SelectedLeagueName = _currentLeague.Name;
            }

            // the league list is what a census request is made against, and it arrives after the first
            // paint: the gem already on screen gets its ask now instead of waiting for another click
            if (SelectedSkill is { } onScreen)
            {
                QueueLadderNotables(onScreen);
            }
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            // Offline is fine: the sample snapshot keeps the app usable.
            LeaguesText = "League list unavailable (offline)";
        }
    }

    private void ApplyLeagues(IndexState index)
    {
        _lastIndexState = index;
        LeagueNames.Clear();
        foreach (var league in index.BuildLeagues)
        {
            LeagueNames.Add(league.Name);
        }

        var active = index.BuildLeagues.FirstOrDefault(l =>
            string.Equals(l.Url, _settings.LeagueUrl, StringComparison.OrdinalIgnoreCase));
        if (active is not null)
        {
            SelectedLeagueName = active.Name;
        }

        LeaguesText = index.BuildLeagues.Count == 0
            ? "No leagues advertised"
            : $"{index.BuildLeagues.Count} leagues advertised";
    }

    private void OnSyncProgress(SyncProgress progress)
    {
        BusyTitle = progress.Phase.ToUpperInvariant();
        BusyMessage = progress.Message;
        var percent = Math.Clamp(progress.Fraction, 0, 1) * 100;
        BusyFraction = progress.Fraction;
        BusyPercent = percent;
        BusyPercentText = Math.Round(percent).ToString("0") + "%";
    }

    private void BeginBusy(string title, string message)
    {
        BusyTitle = title;
        BusyMessage = message;
        BusyDetail = string.Empty;
        BusyFraction = 0;
        BusyPercent = 0;
        BusyPercentText = "0%";
        IsBusy = true;
    }

    private void EndBusy()
    {
        IsBusy = false;
        BusyDetail = string.Empty;
        BusyFraction = 0;
        BusyPercent = 0;
        BusyPercentText = string.Empty;
    }

    private void ReportError(string title, Exception ex)
    {
        LastError = $"{title}: {ex.Message}";
        HasError = true;
        StatusMessage = LastError;
        _sync.Client.Log?.Invoke(LastError);
    }

    private void ClearError()
    {
        HasError = false;
        LastError = string.Empty;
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

    private void UpdateHeader()
    {
        LeagueName = _snapshot.LeagueName.Length > 0 ? _snapshot.LeagueName : "Allflame";
        IsSampleData = _snapshot.IsSample;
        DataSourceText = IsSampleData ? "SYNTHETIC SAMPLE" : "LIVE LADDER";
        // the badge is chrome, so it takes the palette's gold/its own green rather than a fixed amber
        DataSourceColor = IsSampleData ? ThemeManager.ColorOf("Warning") : ThemeManager.ColorOf("Success");

        // The bundled demo snapshot is generated, not scraped, so it must never be
        // labelled like a real snapshot version.
        if (IsSampleData)
        {
            SnapshotText = "demo — not the live ladder";
        }
        else if (_snapshot.SnapshotVersion.Length > 0)
        {
            var version = _snapshot.SnapshotVersion;
            var dash = version.LastIndexOf('-');
            var shortVersion = dash > 0 ? version[(dash + 1)..] : version;
            SnapshotText = "snapshot " + shortVersion;
        }
        else
        {
            SnapshotText = "no snapshot version";
        }

        // a live snapshot with skills but no ladder rows: the lab would look empty for no
        // stated reason, so say it in a strip above the content as well as the status bar.
        // Older snapshots predate the warning field, so the empty ladder is also derived.
        var ladderEmpty = !_snapshot.IsSample &&
                          _snapshot.Skills.Count > 0 &&
                          _snapshot.Skills.All(skill => skill.TopBuilds.Count == 0);

        // older snapshots predate both fields: no DPS anywhere in the sample says the same thing
        var ladderDpsMissing = _snapshot.LadderDpsMissing ||
                               (!_snapshot.IsSample &&
                                _snapshot.Skills.Count > 0 &&
                                _snapshot.Skills.All(skill => skill.TopBuilds.All(build => build.Dps <= 0)) &&
                                _snapshot.Skills.Any(skill => skill.TopBuilds.Count > 0));

        HasLadderWarning = _snapshot.HasLadderWarning || ladderEmpty || ladderDpsMissing;

        var sampled = _snapshot.Characters.Count;
        var summary = _snapshot.LadderResponseSummary;
        var summaryTail = summary.Length > 0 ? " Response: " + summary : string.Empty;

        LadderWarningText = _snapshot.HasLadderWarning
            ? _snapshot.LadderWarning
            : ladderEmpty
                ? sampled > 0
                    ? $"This sync returned no ladder rows, so the {sampled} builds on screen are the characters "
                      + "sampled earlier and the skills carry no DPS. Press SYNC to refresh them." + summaryTail
                    : "poe.ninja listed this league's skills and their popularity, but returned no ladder rows, "
                      + "so there are no characters to sample. Press SYNC to retry; if it stays empty, run "
                      + "tools/ForeverExiled.Capture with --diagnose and send the dump." + summaryTail
                : ladderDpsMissing
                    ? "The ladder rows carried no DPS value, so builds are sampled in poe.ninja's order "
                      + "instead of by DPS. The cluster numbers are real, but the sample is not the top-DPS "
                      + "builds. Press SYNC to retry, or run the capture tool with --diagnose."
                    : string.Empty;

        LastSyncText = Humanize(_snapshot.GeneratedAt);
        LeaguesText = LeagueNames.Count == 0 ? LeaguesText : $"{ LeagueNames.Count} leagues available";
    }

    private static string Humanize(DateTimeOffset timestamp)
    {
        if (timestamp == default)
        {
            return string.Empty;
        }

        var delta = DateTimeOffset.UtcNow - timestamp;
        if (delta < TimeSpan.Zero)
        {
            return "just now";
        }

        return delta.TotalMinutes switch
        {
            < 1 => "just now",
            < 60 => $"{(int)delta.TotalMinutes}m ago",
            < 60 * 24 => $"{(int)delta.TotalHours}h ago",
            _ => $"{(int)delta.TotalDays}d ago",
        };
    }
}
