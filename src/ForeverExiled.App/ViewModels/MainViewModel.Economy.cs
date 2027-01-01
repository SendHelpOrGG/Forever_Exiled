using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Maui.ApplicationModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Diagnostics;
using ForeverExiled.App.Models;
using ForeverExiled.App.Services;

namespace ForeverExiled.App.ViewModels;

/// <summary>Market and Flips state for the Economy destination.</summary>
public partial class MainViewModel
{
    private static readonly HashSet<string> NamedMarketCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Currency", "Quality Currency", "Fragments", "Splinters", "Timeless Emblems", "Delirium Orbs", "Astrolabes", "Catalysts", "Chisels",
        "Tainted Currency", "Eldritch Currency", "Lifeforce", "Threads", "Runegrafts",
        "Allflame Embers", "Tattoos", "Omens", "Ducats", "Enshrouding Crystals",
        "Divination Cards", "Artifacts", "Oils", "Fossils", "Resonators", "Essences",
    };

    private bool _syncingEconomyLeaguePicker;
    private bool _syncingEconomySettings;
    private CancellationTokenSource? _marketSearchDebounce;
    private CancellationTokenSource? _cardPickerSearchDebounce;
    private List<EconomyCardPickerRow>? _cardPickerRows;
    private EconomySnapshot _economySnapshot = new();
    private string _marketSort = "value";
    private bool _sortDescending = true;
    private string _cardSort = "profit";
    private bool _cardSortDescending = true;
    private string _spreadSort = "range";
    private bool _spreadSortDescending = true;
    private bool _useDivineMarketPrices = true;
    private readonly HashSet<string> _selectedCardNames = new(StringComparer.OrdinalIgnoreCase);

    private const double EconomyRowIconWidth = 41.4;
    private const double EconomyMarketIconGap = 10.35;
    private const double EconomyItemNameFontSize = 13.8;
    private const double EconomySpreadIconWidth = 18.4;
    private const double EconomySpreadIconGap = 3.45;
    private const double EconomySpreadTokenMargin = 3.45;
    private const double EconomyItemColumnPadding = 11.5;
    private const double EconomyItemColumnMinWidth = 200;
    private const double EconomyItemColumnMaxWidth = 420;
    private const double EconomyTrendSparklineColumn = 121.9;
    private const double EconomyTrendSparklineGap = 5.75;
    private const double EconomyTrendChangeFontSize = 12.075;
    private const double EconomyTrendTextPadding = 6.9;
    private const double EconomyCardStackFontSize = 11.5;
    private const double EconomyCardColumnMinWidth = 200;
    private const double EconomyCardColumnMaxWidth = 460;
    private const double EconomySpreadColumnMinWidth = 200;
    private const double EconomySpreadColumnMaxWidth = 480;

    public EconomyItemColumnMetrics EconomyColumnMetrics { get; } = new();
    public ObservableCollection<EconomyCategoryItem> EconomyCategories { get; } = new();
    public ResettableObservableCollection<EconomyMarketRow> EconomyMarketRows { get; } = new();
    public ObservableCollection<PillItem> EconomyMarketCurrencyPills { get; } = new();
    public ResettableObservableCollection<EconomyCardFlipRow> EconomyCardFlips { get; } = new();
    public ResettableObservableCollection<EconomyOpportunityRow> EconomySpreadFlips { get; } = new();
    public ObservableCollection<EconomyLeague> EconomyLeagueOptions { get; } = new();
    public ObservableCollection<EconomySortPillItem> EconomySortPills { get; } = new();
    public ObservableCollection<EconomySortPillItem> EconomyCardSortPills { get; } = new();
    public ObservableCollection<EconomySortPillItem> EconomySpreadSortPills { get; } = new();
    public ObservableCollection<PillItem> EconomyHistoryPills { get; } = new();
    public ObservableCollection<string> EconomyMissingIconRows { get; } = new();
    public ObservableCollection<PillItem> EconomyRewardFilterPills { get; } = new();
    public ResettableObservableCollection<EconomyCardPickerRow> EconomyCardPickerRows { get; } = new();

    [ObservableProperty]
    private bool _flipsPaneActive;

    public bool IsMarketPaneActive => !FlipsPaneActive;
    public bool HasEconomyData => _economySnapshot.LatestHour > 0;
    public bool HasEconomyContactEmail => _economy.HasValidContactEmail;
    public bool ShowEconomyContactWarning => !_economy.HasValidContactEmail;
    public bool HasMarketRows => EconomyMarketRows.Count > 0;
    public bool HasCardFlips => EconomyCardFlips.Count > 0;
    public bool HasSpreadFlips => EconomySpreadFlips.Count > 0;
    public bool HasMissingMarketIconRows => EconomyMissingIconRows.Count > 0;

    [ObservableProperty]
    private string _activeFlipPane = "Divination Cards";

    public bool IsDivinationCardsPaneActive => ActiveFlipPane == "Divination Cards";
    public bool IsSpreadPaneActive => ActiveFlipPane == "Spread";

    [ObservableProperty]
    private string _selectedEconomyCategory = "All";

    [ObservableProperty]
    private string _marketSearchText = string.Empty;

    [ObservableProperty]
    private string _marketSortText = "Value · high to low";

    [ObservableProperty]
    private string _cardProfitHeader = "PROFIT ↓";

    [ObservableProperty]
    private string _cardMarginHeader = "MARGIN";

    [ObservableProperty]
    private string _spreadBuyHeader = "BUY ↓";

    [ObservableProperty]
    private string _spreadSellHeader = "SELL ↓";

    [ObservableProperty]
    private string _spreadSeenHeader = "SEEN";

    [ObservableProperty]
    private string _spreadVolumeHeader = "VOLUME C/H";

    [ObservableProperty]
    private string _economyTrendHeader = "24H TREND";

    [ObservableProperty]
    private bool _isRefreshHovered;

    [ObservableProperty]
    private string _economyRewardFilter = "All";

    [ObservableProperty]
    private bool _isCardPickerOpen;

    [ObservableProperty]
    private string _cardPickerSearchText = string.Empty;

    [ObservableProperty]
    private string _cardPickerSummary = string.Empty;

    [ObservableProperty]
    private string _cardPickerEmptyText = string.Empty;

    [ObservableProperty]
    private bool _hasCardPickerRows;

    [ObservableProperty]
    private string _cardListEmptyTitle = "No divination-card sets priced this hour";

    [ObservableProperty]
    private string _cardListEmptyDetail = "A card absent from the latest Faustus digest is shown as no trade (—), not as a missing trade-search price (!).";

    [ObservableProperty]
    private string _economyStatusText = "Waiting for the first closed-hour digest.";

    [ObservableProperty]
    private string _economyIconCoverageText = "ICONS · CHECKING";

    [ObservableProperty]
    private string _economyIconCoverageTooltip = "Waiting for Market rows; counts will reflect local icon files, not rendered images.";

    [ObservableProperty]
    private bool _isMissingMarketIconListVisible;

    [ObservableProperty]
    private string _economyMissingIconDetailsSummary = string.Empty;

    [ObservableProperty]
    private string _marketDivineText = "Divine/Chaos rate unavailable";

    [ObservableProperty]
    private string _marketUpdatedText = "No hourly digest cached";

    [ObservableProperty]
    private string _economyFooterText = string.Empty;

    [ObservableProperty]
    private EconomyLeague? _selectedEconomyLeague;

    // Separate editor draft: this is copied into AppSettings only when Save is pressed.
    [ObservableProperty]
    private string _settingsContactEmail = string.Empty;

    [ObservableProperty]
    private bool _settingsAnimateMarketRows;

    [ObservableProperty]
    private bool _settingsAutoRefreshEconomy = true;

    [ObservableProperty]
    private bool _settingsShowPrivateLeagues;

    public bool IsHistory24Hours => _settings.EconomyHistoryHours < 168;
    public bool IsHistory7Days => _settings.EconomyHistoryHours >= 168;

    partial void OnFlipsPaneActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMarketPaneActive));
        OnPropertyChanged(nameof(FooterCountsText));
    }

    partial void OnActiveFlipPaneChanged(string value)
    {
        OnPropertyChanged(nameof(IsDivinationCardsPaneActive));
        OnPropertyChanged(nameof(IsSpreadPaneActive));
    }

    partial void OnCardPickerSearchTextChanged(string value)
    {
        if (!IsCardPickerOpen)
        {
            return;
        }

        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _cardPickerSearchDebounce, next);
        try
        {
            previous?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        _ = DebounceCardPickerSearchAsync(next);
    }

    private async Task DebounceCardPickerSearchAsync(CancellationTokenSource debounce)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(120), debounce.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (!debounce.IsCancellationRequested &&
                    ReferenceEquals(Volatile.Read(ref _cardPickerSearchDebounce), debounce) &&
                    IsCardPickerOpen)
                {
                    RefreshCardPickerRows();
                }
            });
        }
        catch (OperationCanceledException) when (debounce.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _cardPickerSearchDebounce, null, debounce);
            debounce.Dispose();
        }
    }

    partial void OnMarketSearchTextChanged(string value)
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _marketSearchDebounce, next);
        try
        {
            previous?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        _ = DebounceMarketSearchAsync(next);
    }

    private async Task DebounceMarketSearchAsync(CancellationTokenSource debounce)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(140), debounce.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (!debounce.IsCancellationRequested && ReferenceEquals(Volatile.Read(ref _marketSearchDebounce), debounce))
                {
                    ApplyMarketFilter();
                }
            });
        }
        catch (OperationCanceledException) when (debounce.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _marketSearchDebounce, null, debounce);
            debounce.Dispose();
        }
    }

    partial void OnSelectedEconomyLeagueChanged(EconomyLeague? value)
    {
        if (value is null || _syncingEconomyLeaguePicker)
        {
            return;
        }

        _settings.EconomyLeague = value.Id;
        RefreshSettingsDirtyState();
        if (_initialized)
        {
            EconomyStatusText = "Loading selected league's local history…";
            _economy.Configure(_settings, backfill: false);
        }
    }

    partial void OnSettingsAnimateMarketRowsChanged(bool value)
    {
        _settings.AnimateMarketRows = value;
        MarketRowMotionOptions.AnimationsEnabled = value;
        RefreshSettingsDirtyState();
    }

    partial void OnSettingsAutoRefreshEconomyChanged(bool value)
    {
        _settings.AutoRefreshEconomy = value;
        RefreshSettingsDirtyState();
        if (_initialized && !_syncingEconomySettings)
        {
            _economy.Configure(_settings, backfill: false);
        }
    }

    partial void OnSettingsShowPrivateLeaguesChanged(bool value)
    {
        _settings.ShowPrivateLeagues = value;
        RefreshSettingsDirtyState();
        if (_initialized && !_syncingEconomySettings)
        {
            _economy.Configure(_settings, backfill: false);
        }
        else
        {
            PopulateEconomyLeagues();
        }
    }

    private void InitializeEconomyBindings()
    {
        foreach (var (key, label, needsTradeSearch) in new[]
        {
            ("All", "All markets", false),
            ("Currency", "Currency", false),
            ("Quality Currency", "Quality Currency", false),
            ("Fragments", "Fragments", false),
            ("Splinters", "Splinters", false),
            ("Timeless Emblems", "Timeless Emblems", false),
            ("Delirium Orbs", "Delirium Orbs", false),
            ("Astrolabes", "Astrolabes", false),
            ("Catalysts", "Catalysts", false),
            ("Chisels", "Chisels", false),
            ("Tainted Currency", "Tainted Currency", false),
            ("Eldritch Currency", "Eldritch Currency", false),
            ("Lifeforce", "Lifeforce", false),
            ("Threads", "Threads", false),
            ("Runegrafts", "Runegrafts", false),
            ("Allflame Embers", "Allflame Embers", false),
            ("Tattoos", "Tattoos", false),
            ("Omens", "Omens", false),
            ("Ducats", "Ducats", false),
            ("Enshrouding Crystals", "Enshrouding Crystals", false),
            ("Divination Cards", "Divination Cards", false),
            ("Artifacts", "Artifacts", false),
            ("Oils", "Oils", false),
            ("Fossils", "Fossils", false),
            ("Resonators", "Resonators", false),
            ("Essences", "Essences", false),
            ("Equipment", "Equipment & Gems", true),
        })
        {
            EconomyCategories.Add(new EconomyCategoryItem(
                key,
                label,
                SelectEconomyCategory,
                needsTradeSearch,
                _economy.GetCategoryIcon(key)));
        }
        EconomyCategories[0].IsSelected = true;

        foreach (var (key, label) in new[]
                 {
                     ("value", "VALUE"),
                     ("change", "24H"),
                     ("volume", "VOLUME"),
                 })
        {
            EconomySortPills.Add(new EconomySortPillItem(key, label, SelectEconomySort));
        }
        EconomySortPills.First(pill => pill.Key == _marketSort).IsSelected = true;

        foreach (var (key, label) in new[]
                 {
                     ("profit", "PROFIT"),
                     ("volume", "VOLUME"),
                 })
        {
            EconomyCardSortPills.Add(new EconomySortPillItem(key, label, SelectCardSort));
        }
        EconomyCardSortPills.First(pill => pill.Key == _cardSort).IsSelected = true;

        foreach (var (key, label) in new[]
                 {
                     ("range", "RANGE"),
                     ("seen", "SEEN"),
                     ("volume", "VOLUME"),
                 })
        {
            EconomySpreadSortPills.Add(new EconomySortPillItem(key, label, SelectSpreadSort));
        }
        EconomySpreadSortPills.First(pill => pill.Key == _spreadSort).IsSelected = true;
        RefreshFlipSortHeaders();

        foreach (var (key, label, icon) in new[]
                 {
                     ("divine", "Divine", EconomyMarketRow.DivineOrbIconUri),
                     ("chaos", "Chaos", EconomyMarketRow.ChaosOrbIconUri),
                 })
        {
            EconomyMarketCurrencyPills.Add(new PillItem(key, label, string.Empty, SelectMarketCurrency, icon));
        }
        EconomyMarketCurrencyPills[0].IsSelected = true;

        foreach (var hours in new[] { 24, 168 })
        {
            var label = hours == 24 ? "24h" : "7d";
            EconomyHistoryPills.Add(new PillItem(hours.ToString(CultureInfo.InvariantCulture), label, string.Empty, SelectEconomyHistory));
        }

        foreach (var filter in new[] { "All", "Uniques", "Currency", "Other" })
        {
            EconomyRewardFilterPills.Add(new PillItem(filter, filter, "0", SelectRewardFilter));
        }
        EconomyRewardFilterPills[0].IsSelected = true;

        LoadDivinationCardSelection();
        _economy.SnapshotChanged += OnEconomySnapshotChanged;
        _economy.MarketIconCoverageChanged += OnEconomyIconCoverageChanged;
        _economy.LeaguesChanged += OnEconomyLeaguesChanged;
        _economy.DefaultLeagueResolved += OnDefaultEconomyLeagueResolved;
        PopulateEconomyLeagues();
        SettingsContactEmail = _settings.ContactEmail;
        RefreshEconomySettingsSurface();
        ApplyEconomySnapshot(_economy.CurrentSnapshot);
    }

    [RelayCommand]
    private void ShowMarketPane() => FlipsPaneActive = false;

    [RelayCommand]
    private void ShowFlipsPane() => FlipsPaneActive = true;

    [RelayCommand]
    private void ShowDivinationCardsPane() => ActiveFlipPane = "Divination Cards";

    [RelayCommand]
    private void ShowSpreadPane() => ActiveFlipPane = "Spread";

    [RelayCommand]
    private void ToggleCardPicker()
    {
        if (IsCardPickerOpen)
        {
            IsCardPickerOpen = false;
            return;
        }

        CardPickerSearchText = string.Empty;
        IsCardPickerOpen = true;
        RefreshCardPickerRows();
    }

    [RelayCommand]
    private void CloseCardPicker() => IsCardPickerOpen = false;

    [RelayCommand]
    private void SortMarketByValue() => SetSort("value");

    [RelayCommand]
    private void SortMarketByVolume() => SetSort("volume");

    [RelayCommand]
    private void SortMarketByChange() => SetSort("change");

    [RelayCommand]
    private void HoverRefresh() => IsRefreshHovered = true;

    [RelayCommand]
    private void LeaveRefresh() => IsRefreshHovered = false;

    [RelayCommand]
    private async Task RefreshEconomyAsync()
    {
        if (!_economy.HasValidContactEmail)
        {
            EconomyStatusText = "Enter your email in setting to get Economy data updates";
            return;
        }

        EconomyStatusText = "Checking for the latest closed Faustus digest…";
        try
        {
            await _economy.RefreshNowAsync();
        }
        catch (OperationCanceledException)
        {
            EconomyStatusText = "Refresh cancelled.";
        }
        catch (Exception ex)
        {
            EconomyStatusText = "Refresh failed; saved prices are still available. " + ex.Message;
        }
    }

    private void SelectEconomySort(EconomySortPillItem item) => SetSort(item.Key);

    private void SelectCardSort(EconomySortPillItem item) => SetCardSort(item.Key);

    private void SelectSpreadSort(EconomySortPillItem item) => SetSpreadSort(item.Key);

    private void SetCardSort(string sort)
    {
        if (_cardSort == sort)
        {
            _cardSortDescending = !_cardSortDescending;
        }
        else
        {
            _cardSort = sort;
            _cardSortDescending = true;
        }

        foreach (var pill in EconomyCardSortPills)
        {
            pill.IsSelected = pill.Key == _cardSort;
        }
        RefreshFlipSortHeaders();
        ApplyCardFilter();
    }

    private void SetSpreadSort(string sort)
    {
        if (_spreadSort == sort)
        {
            _spreadSortDescending = !_spreadSortDescending;
        }
        else
        {
            _spreadSort = sort;
            _spreadSortDescending = true;
        }

        foreach (var pill in EconomySpreadSortPills)
        {
            pill.IsSelected = pill.Key == _spreadSort;
        }
        RefreshFlipSortHeaders();
        ApplySpreadSort();
    }

    private void RefreshFlipSortHeaders()
    {
        CardProfitHeader = SortHeader("PROFIT", "profit", _cardSort, _cardSortDescending);
        CardMarginHeader = "MARGIN";
        SpreadBuyHeader = SortHeader("BUY", "range", _spreadSort, _spreadSortDescending);
        SpreadSellHeader = SortHeader("SELL", "range", _spreadSort, _spreadSortDescending);
        SpreadSeenHeader = SortHeader("SEEN", "seen", _spreadSort, _spreadSortDescending);
        SpreadVolumeHeader = SortHeader("VOLUME C/H", "volume", _spreadSort, _spreadSortDescending);
    }

    private static string SortHeader(string label, string sortKey, string activeSortKey, bool descending) =>
        sortKey == activeSortKey ? label + (descending ? " ↓" : " ↑") : label;

    private void SelectMarketCurrency(PillItem pill)
    {
        if (pill.Key is not ("divine" or "chaos"))
        {
            return;
        }

        _useDivineMarketPrices = pill.Key == "divine";
        foreach (var option in EconomyMarketCurrencyPills)
        {
            option.IsSelected = option.Key == pill.Key;
        }
        foreach (var row in _allMarketRows)
        {
            row.IsDivinePrice = _useDivineMarketPrices;
        }
    }

    private void SelectEconomyCategory(EconomyCategoryItem item)
    {
        if (item.NeedsTradeSearch)
        {
            EconomyStatusText = item.Tooltip;
            return;
        }

        SelectedEconomyCategory = item.Key;
        foreach (var category in EconomyCategories)
        {
            category.IsSelected = category.Key == item.Key;
        }
        ApplyMarketFilter();
    }

    private void SelectEconomyHistory(PillItem pill)
    {
        if (!int.TryParse(pill.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
        {
            return;
        }

        _settings.EconomyHistoryHours = hours >= 168 ? 168 : 24;
        RefreshEconomySettingsSurface();
        RefreshSettingsDirtyState();
        OnPropertyChanged(nameof(IsHistory24Hours));
        OnPropertyChanged(nameof(IsHistory7Days));
        _economy.Configure(_settings, backfill: false);
        StatusMessage = hours >= 168 ? "Economy history set to 7 days; Save to backfill missing hours at a safe pace." : "Economy history set to 24 hours.";
    }

    private void SelectRewardFilter(PillItem pill)
    {
        EconomyRewardFilter = pill.Key;
        foreach (var filter in EconomyRewardFilterPills)
        {
            filter.IsSelected = filter.Key == pill.Key;
        }
        ApplyCardFilter();
    }

    private void SetSort(string sort)
    {
        if (_marketSort == sort)
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _marketSort = sort;
            _sortDescending = sort != "change";
        }

        foreach (var pill in EconomySortPills)
        {
            pill.IsSelected = pill.Key == _marketSort;
        }

        var window = _settings.EconomyHistoryHours >= 168 ? "7d" : "24h";
        MarketSortText = sort switch
        {
            "value" => "Value · " + (_sortDescending ? "high to low" : "low to high"),
            "change" => window + " change · " + (_sortDescending ? "high to low" : "low to high"),
            _ => "Volume · " + (_sortDescending ? "high to low" : "low to high"),
        };
        ApplyMarketFilter();
    }

    private void OnEconomySnapshotChanged(EconomySnapshot snapshot) =>
        MainThread.BeginInvokeOnMainThread(() => ApplyEconomySnapshot(snapshot));

    private void OnEconomyIconCoverageChanged(EconomyIconCoverage coverage)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            EconomyMissingIconRows.Clear();
            foreach (var missingRow in coverage.MissingRowLabels)
            {
                EconomyMissingIconRows.Add(missingRow);
            }
            OnPropertyChanged(nameof(HasMissingMarketIconRows));
            EconomyMissingIconDetailsSummary =
                $"{coverage.RowsMissing:N0} Market rows have a supported icon URL without a local cache file.";
            if (!HasMissingMarketIconRows)
            {
                IsMissingMarketIconListVisible = false;
            }

            EconomyIconCoverageText =
                $"ICONS · {coverage.RowsCached:N0} CACHED · {coverage.RowsMissing:N0} MISSING" +
                (HasMissingMarketIconRows ? " · VIEW" : string.Empty);
            var rowsWithoutIconUrl = Math.Max(0, coverage.MarketRows - coverage.RowsWithIcon);
            EconomyIconCoverageTooltip = coverage.MarketRows == 0
                ? "No Market rows are available to check yet."
                : $"{coverage.RowsCached:N0} of {coverage.RowsWithIcon:N0} Market rows with supported icon URLs " +
                  $"have a local file; {coverage.RowsMissing:N0} are missing. " +
                  $"{rowsWithoutIconUrl:N0} of {coverage.MarketRows:N0} total Market rows have no supported URL and are excluded. " +
                  $"Distinct icon URLs cached: {coverage.UniqueUrlsCached:N0} of {coverage.UniqueUrls:N0}. " +
                  "These are cache-file counts, not rendered-image counts. Click VIEW to list missing rows.";
        });
    }

    [RelayCommand]
    private void ToggleMissingMarketIconList()
    {
        if (HasMissingMarketIconRows)
        {
            IsMissingMarketIconListVisible = !IsMissingMarketIconListVisible;
        }
    }

    [RelayCommand]
    private void CloseMissingMarketIconList() => IsMissingMarketIconListVisible = false;

    private void OnEconomyLeaguesChanged(IReadOnlyList<EconomyLeague> leagues) =>
        MainThread.BeginInvokeOnMainThread(PopulateEconomyLeagues);

    private void OnDefaultEconomyLeagueResolved(string league)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            // Leave EconomyLeague empty when the user has not chosen one explicitly. The service
            // resolves the current softcore id again on every launch, so a new league never inherits
            // last season's default.
            if (string.IsNullOrWhiteSpace(_settings.EconomyLeague))
            {
                PopulateEconomyLeagues();
            }
        });
    }

    private void ApplyEconomySnapshot(EconomySnapshot snapshot)
    {
        var previous = _economySnapshot;
        var marketChanged = !ReferenceEquals(previous.Markets, snapshot.Markets);
        var cardsChanged = !ReferenceEquals(previous.DivinationCardFlips, snapshot.DivinationCardFlips) ||
                           previous.DivineInChaos != snapshot.DivineInChaos;
        var spreadsChanged = !ReferenceEquals(previous.SpreadFlips, snapshot.SpreadFlips);
        var priceDataChanged = marketChanged || previous.LatestHour != snapshot.LatestHour ||
                               !string.Equals(previous.League, snapshot.League, StringComparison.OrdinalIgnoreCase);
        _economySnapshot = snapshot;
        OnPropertyChanged(nameof(HasEconomyContactEmail));
        OnPropertyChanged(nameof(ShowEconomyContactWarning));
        EconomyStatusText = snapshot.Status;
        MarketDivineText = snapshot.DivineInChaos > 0
            ? "1 Divine Orb = " + EconomyMarketRow.FormatCurrency(snapshot.DivineInChaos) + " chaos"
            : "Divine/Chaos rate unavailable";
        MarketUpdatedText = snapshot.LatestHour > 0
            ? "Prices updated " + AgeText(snapshot.FetchedAt) + " · hour " + FormatHour(snapshot.LatestHour) + " UTC"
            : "No hourly digest cached";
        EconomyFooterText = snapshot.LatestHour > 0
            ? snapshot.LeagueName + " · hour " + FormatHour(snapshot.LatestHour) + " UTC · " + AgeText(snapshot.FetchedAt)
            : (snapshot.LeagueName.Length > 0 ? snapshot.LeagueName + " · waiting for a closed-hour digest" : "Faustus · waiting for a closed-hour digest");

        if (marketChanged)
        {
            EconomyIconCoverageText = "ICONS · CHECKING";
            EconomyIconCoverageTooltip = "Checking local files for the current Market item icons.";
            IsMissingMarketIconListVisible = false;
            EconomyMissingIconRows.Clear();
            OnPropertyChanged(nameof(HasMissingMarketIconRows));
            _economy.TrackMarketIconCoverage(snapshot.Markets);
            foreach (var category in EconomyCategories)
            {
                category.Count = category.Key switch
                {
                    "All" => snapshot.Markets.Count,
                    "Equipment" => 0,
                    _ => snapshot.Markets.Count(item => CategoryMatches(category.Key, item.Category)),
                };
            }

            _allMarketRows = snapshot.Markets
                .Select(item => new EconomyMarketRow(item, EconomyColumnMetrics, _useDivineMarketPrices))
                .ToList();
            ApplyMarketFilter();
        }
        if (cardsChanged)
        {
            RebuildSelectedCardRows();
            ApplyCardFilter();
        }
        if (spreadsChanged)
        {
            _allSpreadFlipRows = snapshot.SpreadFlips
                .Select(flip => new EconomyOpportunityRow(flip, _economy.ResolveDisplayItem, EconomyColumnMetrics))
                .ToList();
            ApplySpreadSort();
        }
        // The background loop re-emits the same snapshot once a minute to age the timestamp.
        // Only re-measure the table columns when rows actually changed.
        if (marketChanged || cardsChanged || spreadsChanged)
        {
            UpdateEconomyColumnMetrics();
        }

        if (priceDataChanged)
        {
            _routeCache.Clear();
            if (PickedCombo is not null)
            {
                SelectCraftCombo(PickedCombo);
            }
        }

        OnPropertyChanged(nameof(HasEconomyData));
        if (cardsChanged) OnPropertyChanged(nameof(HasCardFlips));
        if (spreadsChanged) OnPropertyChanged(nameof(HasSpreadFlips));
        OnPropertyChanged(nameof(FooterCountsText));
        UpdateFooters();
    }

    private List<EconomyMarketRow> _allMarketRows = new();
    private List<EconomyCardFlipRow> _allCardFlipRows = new();
    private List<EconomyOpportunityRow> _allSpreadFlipRows = new();

    /// <summary>
    /// Sizes each subtab's first column on its own: the Market Item column fits the longest
    /// Market name, the Divination Cards column fits every full "Name ×N → Reward" line, and
    /// the Spread pair column fits every full pair on one line. The Market trend column fits
    /// its widest percentage text, so large changes never clip.
    /// </summary>
    private void UpdateEconomyColumnMetrics()
    {
        var widestMarket = 0d;
        var widestTrend = 0d;
        foreach (var row in _allMarketRows)
        {
            widestMarket = Math.Max(widestMarket,
                EconomyRowIconWidth + EconomyMarketIconGap +
                EconomyTextMetrics.MeasureSemiBold(row.Name, EconomyItemNameFontSize));
            widestTrend = Math.Max(widestTrend,
                EconomyTextMetrics.MeasureSemiBold(row.ChangeText, EconomyTrendChangeFontSize));
        }

        var widestCard = 0d;
        foreach (var row in _allCardFlipRows)
        {
            // Icon column plus the two-line name and "N cards" count, like the Market item cell.
            var textWidth = Math.Max(
                EconomyTextMetrics.MeasureSemiBold(row.Name, EconomyItemNameFontSize),
                EconomyTextMetrics.MeasureSemiBold(row.StackText, EconomyCardStackFontSize));
            widestCard = Math.Max(widestCard, EconomyRowIconWidth + EconomyMarketIconGap + textWidth);
        }

        var widestSpread = 0d;
        foreach (var row in EconomySpreadFlips)
        {
            var width = 0d;
            foreach (var token in row.TitleEntities)
            {
                width += (token.HasImage ? EconomySpreadIconWidth + EconomySpreadIconGap : 0) +
                         EconomyTextMetrics.MeasureSemiBold(token.Text, EconomyItemNameFontSize) +
                         EconomySpreadTokenMargin;
            }

            widestSpread = Math.Max(widestSpread, width);
        }

        EconomyColumnMetrics.ItemColumnWidth = widestMarket <= 0
            ? EconomyItemColumnMetrics.FallbackWidth
            : Math.Clamp(Math.Ceiling(widestMarket + EconomyItemColumnPadding),
                EconomyItemColumnMinWidth, EconomyItemColumnMaxWidth);
        EconomyColumnMetrics.CardColumnWidth = widestCard <= 0
            ? EconomyItemColumnMetrics.FallbackCardWidth
            : Math.Clamp(Math.Ceiling(widestCard + EconomyItemColumnPadding),
                EconomyCardColumnMinWidth, EconomyCardColumnMaxWidth);
        EconomyColumnMetrics.SpreadColumnWidth = widestSpread <= 0
            ? EconomyItemColumnMetrics.FallbackSpreadWidth
            : Math.Clamp(Math.Ceiling(widestSpread + EconomyItemColumnPadding),
                EconomySpreadColumnMinWidth, EconomySpreadColumnMaxWidth);
        EconomyColumnMetrics.TrendColumnWidth = widestTrend <= 0
            ? EconomyItemColumnMetrics.FallbackTrendWidth
            : Math.Ceiling(EconomyTrendSparklineColumn + EconomyTrendSparklineGap +
                widestTrend + EconomyTrendTextPadding);
    }

    private void ApplyMarketFilter()
    {
        MarketPerformanceDiagnostics.BeginFilter();
#if DEBUG
        var totalTimer = Stopwatch.StartNew();
        var categoryTimer = Stopwatch.StartNew();
#endif
        IEnumerable<EconomyMarketRow> categoryRows = _allMarketRows;
        if (!SelectedEconomyCategory.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            categoryRows = categoryRows.Where(item => CategoryMatches(SelectedEconomyCategory, item.Category));
        }

        // Keep the denominator tied to the whole selected category, not the current search results,
        // so narrowing a search does not make every remaining bar jump to a new scale.
        var categoryScaleRows = categoryRows.ToArray();
#if DEBUG
        var categoryMs = categoryTimer.Elapsed.TotalMilliseconds;
        var scaleTimer = Stopwatch.StartNew();
#endif
        var maxVolume = categoryScaleRows
            .Select(item => item.Point.VolumeChaosPerHour)
            .Where(volume => volume > 0 && double.IsFinite(volume))
            .DefaultIfEmpty(0)
            .Max();
        foreach (var item in _allMarketRows)
        {
            item.SetVolumeScale(maxVolume);
        }
#if DEBUG
        var scaleMs = scaleTimer.Elapsed.TotalMilliseconds;
        var sortAndIndexTimer = Stopwatch.StartNew();
#endif

        IEnumerable<EconomyMarketRow> rows = categoryScaleRows;
        var search = MarketSearchText.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(item => item.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                      item.Category.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        rows = _marketSort switch
        {
            "value" => _sortDescending ? rows.OrderByDescending(item => item.SortChaos) : rows.OrderBy(item => item.SortChaos),
            "change" => _sortDescending ? rows.OrderByDescending(item => item.ChangePercent) : rows.OrderBy(item => item.ChangePercent),
            _ => _sortDescending ? rows.OrderByDescending(item => item.Point.VolumeChaosPerHour) : rows.OrderBy(item => item.Point.VolumeChaosPerHour),
        };

        var orderedRows = rows.ToList();
        for (var index = 0; index < orderedRows.Count; index++)
        {
            orderedRows[index].SetMarketListIndex(index);
        }
#if DEBUG
        var sortAndIndexMs = sortAndIndexTimer.Elapsed.TotalMilliseconds;
        var resetTimer = Stopwatch.StartNew();
#endif

        EconomyMarketRows.ReplaceAll(orderedRows);
        OnPropertyChanged(nameof(HasMarketRows));
#if DEBUG
        var resetMs = resetTimer.Elapsed.TotalMilliseconds;
        totalTimer.Stop();
        MarketPerformanceDiagnostics.LogFilter(
            SelectedEconomyCategory,
            search.Length > 0,
            _marketSort + (_sortDescending ? " desc" : " asc"),
            SettingsAnimateMarketRows,
            _allMarketRows.Count,
            categoryScaleRows.Length,
            orderedRows.Count,
            categoryMs,
            scaleMs,
            sortAndIndexMs,
            resetMs,
            totalTimer.Elapsed.TotalMilliseconds);
#endif
    }

    private void ApplyCardFilter()
    {
        var selectedRows = _allCardFlipRows;
        var allCount = selectedRows.Count;
        var uniqueCount = 0;
        var currencyCount = 0;
        foreach (var row in selectedRows)
        {
            if (row.RewardCategory.StartsWith("Unique", StringComparison.OrdinalIgnoreCase))
            {
                uniqueCount++;
            }
            else if (row.RewardCategory.Equals("Currency", StringComparison.OrdinalIgnoreCase))
            {
                currencyCount++;
            }
        }
        var otherCount = Math.Max(0, allCount - uniqueCount - currencyCount);
        foreach (var pill in EconomyRewardFilterPills)
        {
            var count = pill.Key switch
            {
                "All" => allCount,
                "Uniques" => uniqueCount,
                "Currency" => currencyCount,
                "Other" => otherCount,
                _ => 0,
            };
            pill.CountText = count.ToString("N0", CultureInfo.InvariantCulture);
        }

        IEnumerable<EconomyCardFlipRow> rows = selectedRows;
        if (EconomyRewardFilter == "Uniques")
        {
            rows = rows.Where(row => row.RewardCategory.StartsWith("Unique", StringComparison.OrdinalIgnoreCase));
        }
        else if (EconomyRewardFilter == "Currency")
        {
            rows = rows.Where(row => row.RewardCategory.Equals("Currency", StringComparison.OrdinalIgnoreCase));
        }
        else if (EconomyRewardFilter == "Other")
        {
            rows = rows.Where(row => !row.RewardCategory.StartsWith("Unique", StringComparison.OrdinalIgnoreCase) &&
                                     !row.RewardCategory.Equals("Currency", StringComparison.OrdinalIgnoreCase));
        }

        var visibleRows = SortCardRows(rows).ToList();
        EconomyCardFlips.ReplaceAll(visibleRows);
        OnPropertyChanged(nameof(HasCardFlips));
        if (_selectedCardNames.Count == 0)
        {
            CardListEmptyTitle = "No divination cards selected";
            CardListEmptyDetail = "Use Add card to choose from all existing Divination Cards.";
        }
        else if (_allCardFlipRows.Count == 0)
        {
            CardListEmptyTitle = "No divination-card sets priced this hour";
            CardListEmptyDetail = "Refresh Economy once Faustus data is available to price your selected cards.";
        }
        else
        {
            CardListEmptyTitle = "No selected cards match this reward filter";
            CardListEmptyDetail = "Choose All or another reward type to see your selected cards.";
        }
    }

    private bool IsCardSelected(string name) => _selectedCardNames.Contains(name);

    private void LoadDivinationCardSelection()
    {
        _selectedCardNames.Clear();
        if (_settings.EconomyDivinationCardNames is null)
        {
            var defaultKeys = DivinationCards.DefaultKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var card in DivinationCards.All)
            {
                if (defaultKeys.Contains(card.Key))
                {
                    _selectedCardNames.Add(card.Name);
                }
            }
        }
        else
        {
            foreach (var name in _settings.EconomyDivinationCardNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    _selectedCardNames.Add(name.Trim());
                }
            }
        }

        RebuildSelectedCardRows();
        if (IsCardPickerOpen)
        {
            RefreshCardPickerRows();
        }
        ApplyCardFilter();
        UpdateEconomyColumnMetrics();
    }

    private List<EconomyCardPickerRow> EnsureCardPickerRows() =>
        _cardPickerRows ??= DivinationCards.All
            .OrderBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .Select(card => new EconomyCardPickerRow(card, AddDivinationCard))
            .ToList();

    private void RefreshCardPickerRows()
    {
        var search = CardPickerSearchText.Trim();
        var allRows = EnsureCardPickerRows();
        var available = new List<EconomyCardPickerRow>(allRows.Count);
        foreach (var row in allRows)
        {
            if (IsCardSelected(row.Name))
            {
                continue;
            }
            if (search.Length > 0 &&
                !row.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !row.Card.Reward.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            available.Add(row);
        }

        EconomyCardPickerRows.ReplaceAll(available);
        HasCardPickerRows = available.Count > 0;
        var selectedKnown = allRows.Count(row => IsCardSelected(row.Name));
        CardPickerSummary = selectedKnown + " of " + allRows.Count + " cards selected" +
            (search.Length > 0 ? " · " + available.Count + " match" : string.Empty);
        CardPickerEmptyText = search.Length > 0
            ? "No unselected cards match this search."
            : selectedKnown > 0 && selectedKnown == allRows.Count
                ? "All cards are already in your list."
                : "No cards are available to add.";
    }

    private EconomyCardFlipRow CreateCardRow(EconomyDivinationCardFlip flip) =>
        new(flip,
            _economy.ResolveDisplayItem(flip.Reward).Image,
            _economySnapshot.DivineInChaos,
            EconomyColumnMetrics,
            RemoveDivinationCard);

    private void RebuildSelectedCardRows()
    {
        _allCardFlipRows = _economySnapshot.DivinationCardFlips
            .Where(flip => IsCardSelected(flip.Name))
            .Select(CreateCardRow)
            .ToList();
    }

    private void AddDivinationCard(EconomyCardPickerRow row)
    {
        if (!_selectedCardNames.Add(row.Name))
        {
            return;
        }

        var flip = _economySnapshot.DivinationCardFlips.FirstOrDefault(item =>
            item.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        if (flip is not null)
        {
            _allCardFlipRows.RemoveAll(item => item.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
            _allCardFlipRows.Add(CreateCardRow(flip));
        }

        PersistDivinationCardSelection();
        RefreshCardPickerRows();
        ApplyCardFilter();
        UpdateEconomyColumnMetrics();
    }

    private void RemoveDivinationCard(EconomyCardFlipRow row)
    {
        if (!_selectedCardNames.Remove(row.Name))
        {
            return;
        }

        _allCardFlipRows.RemoveAll(item => item.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        PersistDivinationCardSelection();
        if (IsCardPickerOpen)
        {
            RefreshCardPickerRows();
        }
        ApplyCardFilter();
        UpdateEconomyColumnMetrics();
    }

    private void PersistDivinationCardSelection()
    {
        _settings.EconomyDivinationCardNames = _selectedCardNames
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _store.SaveSettings(_settings);
        RefreshSettingsDirtyState();
    }

    private IEnumerable<EconomyCardFlipRow> SortCardRows(IEnumerable<EconomyCardFlipRow> rows)
    {
        IOrderedEnumerable<EconomyCardFlipRow> ordered;
        if (_cardSort == "volume")
        {
            ordered = _cardSortDescending
                ? rows.OrderByDescending(row => row.Flip.VolumeChaosPerHour)
                : rows.OrderBy(row => row.Flip.VolumeChaosPerHour);
            ordered = ordered
                .ThenByDescending(row => row.HasMarketData && row.HasRewardPrice)
                .ThenByDescending(row => row.Flip.ProfitChaos);
        }
        else
        {
            var pricedFirst = rows.OrderByDescending(row => row.HasMarketData && row.HasRewardPrice);
            ordered = _cardSortDescending
                ? pricedFirst.ThenByDescending(row => row.Flip.ProfitChaos)
                : pricedFirst.ThenBy(row => row.Flip.ProfitChaos);
            ordered = ordered.ThenByDescending(row => row.Flip.SetCostChaos);
        }

        return ordered
            .ThenByDescending(row => row.Flip.ProfitChaos)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase);
    }

    private void ApplySpreadSort()
    {
        IOrderedEnumerable<EconomyOpportunityRow> rows = _spreadSort switch
        {
            "seen" => _spreadSortDescending
                ? _allSpreadFlipRows.OrderByDescending(row => row.Opportunity.HoursSeen)
                : _allSpreadFlipRows.OrderBy(row => row.Opportunity.HoursSeen),
            "volume" => _spreadSortDescending
                ? _allSpreadFlipRows.OrderByDescending(row => row.Opportunity.VolumeChaosPerHour)
                : _allSpreadFlipRows.OrderBy(row => row.Opportunity.VolumeChaosPerHour),
            _ => _spreadSortDescending
                ? _allSpreadFlipRows.OrderByDescending(row => row.Opportunity.MarginPercent)
                : _allSpreadFlipRows.OrderBy(row => row.Opportunity.MarginPercent),
        };

        var ordered = rows
            .ThenByDescending(row => row.Opportunity.MarginPercent)
            .ThenByDescending(row => row.Opportunity.VolumeChaosPerHour)
            .ThenBy(row => row.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
        EconomySpreadFlips.ReplaceAll(ordered);
        OnPropertyChanged(nameof(HasSpreadFlips));
    }

    private void PopulateEconomyLeagues()
    {
        var selectedId = _settings.EconomyLeague;
        var leagues = _economy.Leagues;
        _syncingEconomyLeaguePicker = true;
        try
        {
            EconomyLeagueOptions.Clear();
            EconomyLeagueOptions.Add(new EconomyLeague(string.Empty, "Current softcore (auto)", "Default", false));
            foreach (var league in leagues)
            {
                EconomyLeagueOptions.Add(league);
            }

            SelectedEconomyLeague = EconomyLeagueOptions.FirstOrDefault(item => item.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase))
                ?? EconomyLeagueOptions.FirstOrDefault(item => item.IsCurrent &&
                    !item.Id.Contains("Hardcore", StringComparison.OrdinalIgnoreCase) &&
                    !item.Id.Contains("SSF", StringComparison.OrdinalIgnoreCase) &&
                    !item.Id.Contains("Ruthless", StringComparison.OrdinalIgnoreCase))
                ?? EconomyLeagueOptions.FirstOrDefault();
        }
        finally
        {
            _syncingEconomyLeaguePicker = false;
        }
    }

    private void RefreshEconomySettingsSurface()
    {
        _syncingEconomySettings = true;
        try
        {
            SettingsAnimateMarketRows = _settings.AnimateMarketRows;
            SettingsAutoRefreshEconomy = _settings.AutoRefreshEconomy;
            SettingsShowPrivateLeagues = _settings.ShowPrivateLeagues;
            _syncingEconomyLeaguePicker = true;
            try
            {
                SelectedEconomyLeague = EconomyLeagueOptions.FirstOrDefault(item => item.Id.Equals(_settings.EconomyLeague, StringComparison.OrdinalIgnoreCase))
                    ?? EconomyLeagueOptions.FirstOrDefault(item => item.IsCurrent &&
                        !item.Id.Contains("Hardcore", StringComparison.OrdinalIgnoreCase) &&
                        !item.Id.Contains("SSF", StringComparison.OrdinalIgnoreCase) &&
                        !item.Id.Contains("Ruthless", StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _syncingEconomyLeaguePicker = false;
            }

            var historyLabel = _settings.EconomyHistoryHours >= 168 ? "7d" : "24h";
            EconomyTrendHeader = historyLabel.ToUpperInvariant() + " TREND";
            var changeSortPill = EconomySortPills.FirstOrDefault(pill => pill.Key == "change");
            if (changeSortPill is not null)
            {
                changeSortPill.Label = historyLabel.ToUpperInvariant();
            }
            if (_marketSort == "change")
            {
                MarketSortText = historyLabel + " change · " + (_sortDescending ? "high to low" : "low to high");
            }
            foreach (var pill in EconomyHistoryPills)
            {
                pill.IsSelected = int.TryParse(pill.Key, out var hours) && hours == _settings.EconomyHistoryHours;
            }
            OnPropertyChanged(nameof(IsHistory24Hours));
            OnPropertyChanged(nameof(IsHistory7Days));
            OnPropertyChanged(nameof(HasEconomyContactEmail));
            OnPropertyChanged(nameof(ShowEconomyContactWarning));
        }
        finally
        {
            _syncingEconomySettings = false;
        }
        RefreshSettingsDirtyState();
    }

    private static bool CategoryMatches(string selected, string actual)
    {
        if (selected.Equals("Other", StringComparison.OrdinalIgnoreCase))
        {
            return !NamedMarketCategories.Contains(actual);
        }

        return selected.Equals(actual, StringComparison.OrdinalIgnoreCase);
    }

    private static string AgeText(DateTimeOffset fetchedAt)
    {
        if (fetchedAt == default) return "unknown age";
        var age = DateTimeOffset.UtcNow - fetchedAt;
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return Math.Max(1, (int)age.TotalMinutes) + " min ago";
        if (age < TimeSpan.FromDays(1)) return Math.Max(1, (int)age.TotalHours) + " hr ago";
        return Math.Max(1, (int)age.TotalDays) + " d ago";
    }

    private static string FormatHour(long hour)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(hour).UtcDateTime.ToString("HH:00", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return "--:--";
        }
    }
}
