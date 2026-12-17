using CommunityToolkit.Mvvm.ComponentModel;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// The shell around the screens: which sidebar destination is open and which pane of the
/// Cluster Jewels tab is showing.
///
/// The two screens that do not exist yet still open — onto a page that says, in one line, what
/// will live there. A sidebar row that does nothing when clicked reads as a bug; one marked SOON
/// that explains itself reads as a plan. Economy and Watcher's Eyes are implemented destinations.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Title, one-line intent and icon for each destination still to be built.</summary>
    private static readonly Dictionary<AppTab, (string Title, string Subtitle, string Image)> PlannedCopy = new()
    {
        [AppTab.RareItems] = (
            "Rare Items",
            "The rare gear behind the top builds — slot by slot, mod by mod, with what it costs to make.",
            "nav_ring.png"),
        [AppTab.Flasks] = (
            "Flasks",
            "Life, mana and utility flask lineups the sampled builds settle on, with suffixes and enchants.",
            "nav_flask.png"),
    };

    [ObservableProperty]
    private ClusterPane _activePane = ClusterPane.Lab;

    [ObservableProperty]
    private string _plannedTitle = string.Empty;

    [ObservableProperty]
    private string _plannedSubtitle = string.Empty;

    [ObservableProperty]
    private string _plannedImage = string.Empty;

    /// <summary>"Cluster Jewels / Lab" — what the top bar says is on screen.</summary>
    [ObservableProperty]
    private string _activeCrumb = "Cluster Jewels / Lab";

    public bool IsLabPaneActive => ActivePane == ClusterPane.Lab;

    public bool IsMetaPaneActive => ActivePane == ClusterPane.Meta;

    public bool IsClusterJewelsActive => ActiveTab == AppTab.ClusterJewels;

    /// <summary>True on the Watcher's Eyes destination, which is a screen of its own now.</summary>
    public bool IsWatchersEyesActive => ActiveTab == AppTab.WatchersEyes;

    /// <summary>The Faustus Market and Flips destination.</summary>
    public bool IsEconomyActive => ActiveTab == AppTab.Economy;

    public bool IsSettingsActive => ActiveTab == AppTab.Settings;

    /// <summary>
    /// The footer's left run: what the snapshot holds, in the study's phrasing — builds, characters,
    /// jewels, combinations. Refreshed whenever the analysis is republished.
    /// </summary>
    public string FooterCountsText
    {
        get
        {
            if (IsEconomyActive && EconomyFooterText.Length > 0)
            {
                return EconomyFooterText;
            }

            var global = _analysis.Global;
            return string.Join(" · ",
                DpsFormatter.Count(global.TotalBuildsInLeague) + " builds",
                DpsFormatter.Count(global.CharactersSampled) + " characters",
                DpsFormatter.Count(global.JewelsCatalogued) + " jewels",
                Combos.Count + (Combos.Count == 1 ? " combination" : " combinations"));
        }
    }

    /// <summary>
    /// The footer's right run: the snapshot, and whatever the last action said. The bar carries the
    /// commit and nothing else, so this is where the document says what it is - a sample admits it
    /// here, beside the version it came stamped with, and never in the bar.
    /// </summary>
    public string FooterRightText =>
        (FontNote.Length > 0 ? FontNote + " · " : string.Empty) +
        (StatusMessage.Length > 0 ? StatusMessage + " · " : string.Empty) +
        (SnapshotText.Length > 0 ? "snapshot " + SnapshotText : "no snapshot loaded") +
        (IsSampleData ? " · sample dataset" : string.Empty);

    public string TotalBuildsText => DpsFormatter.Count(_analysis.Global.TotalBuildsInLeague);

    public string TotalCharactersText => DpsFormatter.Count(_analysis.Global.CharactersSampled);

    public string TotalJewelsText => DpsFormatter.Count(_analysis.Global.JewelsCatalogued);

    /// <summary>The plate behind the frame: one painting per destination, the same six the study uses.</summary>
    public string ActivePlate => ActiveTab switch
    {
        AppTab.WatchersEyes => "plate_watchers.jpg",
        AppTab.RareItems => "plate_rare.jpg",
        AppTab.Flasks => "plate_flasks.jpg",
        AppTab.Economy => "plate_economy.jpg",
        AppTab.Settings => "plate_settings.jpg",
        _ => "plate_clusters.jpg",
    };

    /// <summary>True for any destination whose screen is still a placeholder.</summary>
    public bool IsPlannedTabActive => PlannedCopy.ContainsKey(ActiveTab);

    partial void OnActivePaneChanged(ClusterPane value)
    {
        OnPropertyChanged(nameof(IsLabPaneActive));
        OnPropertyChanged(nameof(IsMetaPaneActive));

        foreach (var pill in PanePills)
        {
            pill.IsSelected = string.Equals(pill.Key, value.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        UpdateCrumb();
    }

    public void SelectPane(ClusterPane pane) => ActivePane = pane;

    private void SelectPanePill(PillItem pill)
    {
        if (Enum.TryParse<ClusterPane>(pill.Key, ignoreCase: true, out var pane))
        {
            SelectPane(pane);
        }
    }

    /// <summary>Fills the placeholder copy for the destination that just opened, and refreshes the crumb.</summary>
    private void ApplyShellCopy()
    {
        if (PlannedCopy.TryGetValue(ActiveTab, out var planned))
        {
            PlannedTitle = planned.Title;
            PlannedSubtitle = planned.Subtitle;
            PlannedImage = planned.Image;
        }

        UpdateCrumb();
    }

    private void UpdateFooters()
    {
        OnPropertyChanged(nameof(FooterCountsText));
        OnPropertyChanged(nameof(FooterRightText));
        OnPropertyChanged(nameof(TotalBuildsText));
        OnPropertyChanged(nameof(TotalCharactersText));
        OnPropertyChanged(nameof(TotalJewelsText));
    }

    private void UpdateCrumb() => ActiveCrumb = ActiveTab switch
    {
        AppTab.ClusterJewels => $"Cluster Jewels / {ActivePane}",
        AppTab.WatchersEyes => "Watcher's Eyes",
        AppTab.Economy => "Economy",
        AppTab.Settings => "Settings",
        _ => PlannedCopy.TryGetValue(ActiveTab, out var planned) ? planned.Title : "Cluster Jewels",
    };
}
