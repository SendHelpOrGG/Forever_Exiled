using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>A clickable category in the Market rail.</summary>
public sealed partial class EconomyCategoryItem : ObservableObject
{
    public EconomyCategoryItem(
        string key,
        string label,
        Action<EconomyCategoryItem> onSelected,
        bool needsTradeSearch = false,
        string icon = "")
    {
        Key = key;
        Label = label;
        NeedsTradeSearch = needsTradeSearch;
        Icon = icon;
        Command = new RelayCommand(() => onSelected(this));
    }

    public string Key { get; }
    public string Label { get; }
    public bool NeedsTradeSearch { get; }
    public string Icon { get; }
    public bool HasIcon => !string.IsNullOrWhiteSpace(Icon);
    public string Tooltip => NeedsTradeSearch ? "Needs trade search — not requested yet" : Label;
    public RelayCommand Command { get; }

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;
}

/// <summary>A styleable, accessible sort pill in the Market toolbar.</summary>
public sealed partial class EconomySortPillItem : ObservableObject
{
    public EconomySortPillItem(string key, string label, Action<EconomySortPillItem> onSelected)
    {
        Key = key;
        _label = label;
        Command = new RelayCommand(() => onSelected(this));
    }

    public string Key { get; }
    public RelayCommand Command { get; }

    [ObservableProperty]
    private string _label;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;
}

/// <summary>One addable card in the searchable Divination Cards picker.</summary>
public sealed class EconomyCardPickerRow
{
    public EconomyCardPickerRow(DivinationCardDefinition card, Action<EconomyCardPickerRow> onAdd)
    {
        Card = card;
        Name = card.Name;
        StackText = card.StackSize > 0
            ? card.StackSize.ToString(CultureInfo.InvariantCulture) + " cards"
            : "? cards";
        var reward = string.IsNullOrWhiteSpace(card.Reward) ? "Reward not mapped" : card.Reward;
        RewardText = (card.RewardCount > 1
                         ? card.RewardCount.ToString(CultureInfo.InvariantCulture) + " × "
                         : string.Empty) + reward;
        DetailText = StackText + " · " + RewardText;
        AddCommand = new RelayCommand(() => onAdd(this));
    }

    public DivinationCardDefinition Card { get; }
    public string Name { get; }
    public string StackText { get; }
    public string RewardText { get; }
    public string DetailText { get; }
    public RelayCommand AddCommand { get; }
}

/// <summary>Shared Item column width for every Economy table, measured across all tabs.</summary>
public sealed partial class EconomyItemColumnMetrics : ObservableObject
{
    public const double FallbackWidth = 300;
    public const double FallbackTrendWidth = 195.5;
    public const double FallbackCardWidth = 380;
    public const double FallbackSpreadWidth = 300;

    [ObservableProperty]
    private double _itemColumnWidth = FallbackWidth;

    [ObservableProperty]
    private double _trendColumnWidth = FallbackTrendWidth;

    [ObservableProperty]
    private double _cardColumnWidth = FallbackCardWidth;

    [ObservableProperty]
    private double _spreadColumnWidth = FallbackSpreadWidth;
}

/// <summary>One sortable, searchable row in the full-volume Market browser.</summary>
public sealed partial class EconomyMarketRow : ObservableObject
{
    public const string ChaosOrbIconUri = "https://web.poecdn.com/image/Art/2DItems/Currency/CurrencyRerollRare.png?scale=1&h=1&w=1";
    // The market catalog's Divine Orb artwork is CurrencyModValues.png, not CurrencyDivineOrb.png.
    public const string DivineOrbIconUri = "https://web.poecdn.com/image/Art/2DItems/Currency/CurrencyModValues.png?scale=1&h=1&w=1";

    public EconomyMarketRow(EconomyPricePoint point, EconomyItemColumnMetrics columnMetrics, bool isDivinePrice = true)
    {
        Point = point;
        ColumnMetrics = columnMetrics;
        _isDivinePrice = isDivinePrice;
        Name = point.Name;
        Category = point.Category;
        Image = point.Image;
        HasImage = !string.IsNullOrWhiteSpace(point.Image);
        // Older persisted snapshots do not carry the LastKnown fields yet; fall back to the
        // stored price so a stale row still has a value until raw history rebuilds it.
        var lastKnownChaos = point.LastKnownChaos > 0 ? point.LastKnownChaos : point.Chaos;
        var lastKnownDivine = point.LastKnownDivine > 0 ? point.LastKnownDivine : point.Divine;
        var hasLastKnownChaos = point.HasPriceHistory && lastKnownChaos > 0;
        var hasLastKnownDivine = point.HasPriceHistory && lastKnownDivine > 0;
        ChaosText = !point.IsTradedInLatestHour
            ? (hasLastKnownChaos ? FormatCurrency(lastKnownChaos) : "—")
            : point.Chaos > 0 ? FormatCurrency(point.Chaos) : "n/a";
        DivineText = !point.IsTradedInLatestHour
            ? (hasLastKnownDivine ? FormatCurrency(lastKnownDivine) : "—")
            : point.Divine > 0 ? FormatCurrency(point.Divine) : "n/a";
        ChaosIcon = ChaosOrbIconUri;
        DivineIcon = DivineOrbIconUri;
        HasChaosPrice = point.IsTradedInLatestHour ? point.Chaos > 0 : hasLastKnownChaos;
        HasDivinePrice = point.IsTradedInLatestHour ? point.Divine > 0 : hasLastKnownDivine;
        SortChaos = point.IsTradedInLatestHour
            ? point.Chaos
            : hasLastKnownChaos ? lastKnownChaos : point.Chaos;
        VolumeText = point.IsTradedInLatestHour ? FormatVolume(point.VolumeChaosPerHour) : "—";
        ChangePercent = point.ChangePercent;
        ChangeText = (point.ChangePercent > 0 ? "+" : string.Empty) + point.ChangePercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        IsPositive = point.ChangePercent > 0;
        IsNegative = point.ChangePercent < 0;
        Sparkline = point.Sparkline;
        IsTradedInLatestHour = point.IsTradedInLatestHour;
        DetailText = !point.HasPriceHistory
            ? $"{point.Name} · traded in retained Faustus history, but no Chaos conversion path is available; price and chaos volume are unavailable."
            : point.IsTradedInLatestHour
                ? $"{point.Name} · {point.Category} · latest closed hour"
                : $"{point.Name} · no Faustus trade in the latest closed hour; showing the last known price. Volume is unavailable.";
    }

    public EconomyPricePoint Point { get; }
    public EconomyItemColumnMetrics ColumnMetrics { get; }
    public string Name { get; }
    public string Category { get; }
    public string Image { get; }
    public bool HasImage { get; }
    public string ChaosText { get; }
    public string DivineText { get; }
    public string ChaosIcon { get; }
    public string DivineIcon { get; }
    public bool HasChaosPrice { get; }
    public bool HasDivinePrice { get; }
    public double SortChaos { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedPriceText))]
    [NotifyPropertyChangedFor(nameof(SelectedPriceIcon))]
    [NotifyPropertyChangedFor(nameof(HasSelectedPrice))]
    private bool _isDivinePrice;

    partial void OnIsDivinePriceChanged(bool value) => OnPropertyChanged(nameof(IsStalePrice));

    public string SelectedPriceText => IsDivinePrice ? DivineText : ChaosText;
    public string SelectedPriceIcon => IsDivinePrice ? DivineIcon : ChaosIcon;
    public bool HasSelectedPrice => IsDivinePrice ? HasDivinePrice : HasChaosPrice;
    public bool IsStalePrice => !IsTradedInLatestHour && HasSelectedPrice;
    public string VolumeText { get; }
    public bool HasVolume => IsTradedInLatestHour;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeBarScale))]
    private double _volumeBarPercent;

    public double VolumeBarScale => VolumeBarPercent / 100d;

    public void SetVolumeScale(double maxVolume)
    {
        var volume = Point.VolumeChaosPerHour;
        VolumeBarPercent = maxVolume > 0 && double.IsFinite(maxVolume) &&
                           volume > 0 && double.IsFinite(volume)
            ? Math.Clamp(volume / maxVolume * 100, 0, 100)
            : 0;
    }

    public double ChangePercent { get; }
    public string ChangeText { get; }
    public bool IsPositive { get; }
    public bool IsNegative { get; }
    public IReadOnlyList<double> Sparkline { get; }
    public bool IsTradedInLatestHour { get; }
    public string DetailText { get; }

    /// <summary>Zero-based position in the current filtered and sorted Market list, used for reveal cadence.</summary>
    public int MarketListIndex { get; private set; }

    public void SetMarketListIndex(int index) => MarketListIndex = Math.Max(0, index);

    public static string FormatCurrency(double value) => value.ToString(value >= 100 ? "N0" : "0.##", CultureInfo.InvariantCulture);

    public static string FormatVolume(double value) => value switch
    {
        >= 1_000_000_000 => (value / 1_000_000_000).ToString("0.##", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (value / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (value / 1_000).ToString("0.#", CultureInfo.InvariantCulture) + "K",
        > 0 => value.ToString("N0", CultureInfo.InvariantCulture),
        _ => "0",
    };
}

/// <summary>
/// Divination-card row: the set cost comes from Faustus. The reward side is priced locally when
/// the reward item is already in Faustus data (for example Divine Orb or Mirror of Kalandra);
/// other rewards keep the ! badge until a trade search supplies their price.
/// </summary>
public sealed partial class EconomyCardFlipRow : ObservableObject
{
    private readonly double _divineInChaos;

    private readonly record struct PriceLines(
        string Primary,
        string Secondary,
        string PrimaryIcon,
        string SecondaryIcon,
        bool HasSecondary);

    public EconomyCardFlipRow(
        EconomyDivinationCardFlip flip,
        string rewardImage,
        double divineInChaos,
        EconomyItemColumnMetrics columnMetrics,
        Action<EconomyCardFlipRow>? onRemove = null)
    {
        Flip = flip;
        RemoveCommand = new RelayCommand(() => onRemove?.Invoke(this));
        ColumnMetrics = columnMetrics;
        _divineInChaos = divineInChaos;
        Name = flip.Name;
        Image = flip.Image;
        HasImage = !string.IsNullOrWhiteSpace(flip.Image);
        RewardImage = rewardImage;
        HasRewardImage = !string.IsNullOrWhiteSpace(rewardImage);
        HasMarketData = flip.HasMarketData;
        Reward = flip.Reward;
        RewardCategory = flip.RewardCategory;
        var rewardCount = Math.Max(1, flip.RewardCount);
        StackText = flip.StackSize > 0
            ? flip.StackSize.ToString(CultureInfo.InvariantCulture) + " cards"
            : "? cards";
        BuyLine = (flip.StackSize > 0 ? flip.StackSize.ToString(CultureInfo.InvariantCulture) : "?") +
                  " × " + flip.Name;
        RewardLine = rewardCount.ToString(CultureInfo.InvariantCulture) + " × " +
                     (string.IsNullOrWhiteSpace(flip.Reward) ? "Reward not mapped" : flip.Reward);
        HasCost = flip.HasMarketData && flip.StackSize > 0 && flip.SetCostChaos > 0;
        CardUnitText = HasCost ? FormatEach(flip.CardChaos) : "—";
        HasRewardPrice = flip.HasRewardPrice && flip.RewardUnitChaos > 0;
        RewardUnitText = HasRewardPrice ? FormatEach(flip.RewardUnitChaos) : "Needs trade search";

        if (HasCost)
        {
            var cost = BuildLines(flip.SetCostChaos, signed: false);
            CostPrimaryText = cost.Primary;
            CostSecondaryText = cost.Secondary;
            CostPrimaryIcon = cost.PrimaryIcon;
            CostSecondaryIcon = cost.SecondaryIcon;
            HasCostSecondary = cost.HasSecondary;
        }
        else
        {
            CostPrimaryText = "—";
            CostSecondaryText = string.Empty;
            CostPrimaryIcon = string.Empty;
            CostSecondaryIcon = string.Empty;
            HasCostSecondary = false;
        }

        if (HasRewardPrice)
        {
            var revenue = BuildLines(flip.RevenueChaos, signed: false);
            RevenuePrimaryText = revenue.Primary;
            RevenueSecondaryText = revenue.Secondary;
            RevenuePrimaryIcon = revenue.PrimaryIcon;
            RevenueSecondaryIcon = revenue.SecondaryIcon;
            HasRevenueSecondary = revenue.HasSecondary;
        }
        else
        {
            RevenuePrimaryText = string.Empty;
            RevenueSecondaryText = string.Empty;
            RevenuePrimaryIcon = string.Empty;
            RevenueSecondaryIcon = string.Empty;
            HasRevenueSecondary = false;
        }
        ShowRevenueMissing = !HasRewardPrice;

        HasProfit = HasRewardPrice && HasCost;
        if (HasProfit)
        {
            var profitChaos = flip.RevenueChaos - flip.SetCostChaos;
            var profit = BuildLines(profitChaos, signed: true);
            ProfitPrimaryText = profit.Primary;
            ProfitSecondaryText = profit.Secondary;
            ProfitPrimaryIcon = profit.PrimaryIcon;
            ProfitSecondaryIcon = profit.SecondaryIcon;
            HasProfitSecondary = profit.HasSecondary;
            ProfitIsPositive = profitChaos > 0;
            ProfitIsNegative = profitChaos < 0;
            MarginText = FormatSignedPercent(flip.MarginPercent);
            MarginIsPositive = flip.MarginPercent > 0;
            MarginIsNegative = flip.MarginPercent < 0;
            ConfidenceText = flip.RewardTradedInLatestHour ? "High" : "Medium";
            HasConfidence = true;
        }
        else
        {
            ProfitPrimaryText = HasRewardPrice ? "—" : string.Empty;
            ProfitSecondaryText = string.Empty;
            ProfitPrimaryIcon = string.Empty;
            ProfitSecondaryIcon = string.Empty;
            HasProfitSecondary = false;
            MarginText = HasRewardPrice ? "—" : string.Empty;
            ConfidenceText = HasRewardPrice ? "—" : string.Empty;
            HasConfidence = false;
        }
        ShowProfitMissing = !HasRewardPrice;
        ShowMarginMissing = !HasRewardPrice;
        ShowConfidenceMissing = !HasRewardPrice;
        IsHighConfidence = ConfidenceText == "High";
        IsMediumConfidence = ConfidenceText == "Medium";

        var cardPriceText = flip.CardTradedInLatestHour
            ? $"{flip.StackSize} × {flip.Name} at {EconomyMarketRow.FormatCurrency(flip.CardChaos)} chaos each."
            : $"{flip.StackSize} × {flip.Name} at the last known price of {EconomyMarketRow.FormatCurrency(flip.CardChaos)} chaos each.";
        var rewardPriceText = HasRewardPrice
            ? $"Reward: {rewardCount} × {flip.Reward} priced from {(flip.RewardTradedInLatestHour ? "local Faustus data" : "the last known local Faustus price")}."
            : "Reward price needs a trade search.";
        DetailText = !flip.HasMarketData
            ? $"No Faustus trade for {flip.Name} in retained history."
            : flip.StackSize > 0
                ? cardPriceText + " " + rewardPriceText
                : $"{flip.Name} {(flip.CardTradedInLatestHour ? "traded" : "last traded")} at {EconomyMarketRow.FormatCurrency(flip.CardChaos)} chaos each, but its stack size is unavailable, so set cost cannot be calculated.";
    }

    public EconomyDivinationCardFlip Flip { get; }
    public RelayCommand RemoveCommand { get; }
    public EconomyItemColumnMetrics ColumnMetrics { get; }
    public string Name { get; }
    public string Image { get; }
    public bool HasImage { get; }
    public string StackText { get; }
    public string BuyLine { get; }
    public string Reward { get; }
    public string RewardLine { get; }
    public string RewardImage { get; }
    public bool HasRewardImage { get; }
    public string RewardCategory { get; }
    public bool HasMarketData { get; }
    public bool HasCost { get; }
    public bool HasRewardPrice { get; }
    public bool HasProfit { get; }
    public string CardUnitText { get; }
    public string RewardUnitText { get; }

    public string CostPrimaryText { get; }
    public string CostSecondaryText { get; }
    public string CostPrimaryIcon { get; }
    public string CostSecondaryIcon { get; }
    public bool HasCostSecondary { get; }

    public string RevenuePrimaryText { get; }
    public string RevenueSecondaryText { get; }
    public string RevenuePrimaryIcon { get; }
    public string RevenueSecondaryIcon { get; }
    public bool HasRevenueSecondary { get; }
    public bool ShowRevenueMissing { get; }

    public string ProfitPrimaryText { get; }
    public string ProfitSecondaryText { get; }
    public string ProfitPrimaryIcon { get; }
    public string ProfitSecondaryIcon { get; }
    public bool HasProfitSecondary { get; }
    public bool ProfitIsPositive { get; }
    public bool ProfitIsNegative { get; }
    public bool ShowProfitMissing { get; }

    public string MarginText { get; }
    public bool MarginIsPositive { get; }
    public bool MarginIsNegative { get; }
    public bool ShowMarginMissing { get; }

    public string ConfidenceText { get; }
    public bool HasConfidence { get; }
    public bool IsHighConfidence { get; }
    public bool IsMediumConfidence { get; }
    public bool ShowConfidenceMissing { get; }

    public string DetailText { get; }
    public string TradeSearchTooltip => "Needs trade search — not requested yet";
    public string ExpandGlyph => IsExpanded ? "⌃" : "⌄";

    [ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(ExpandGlyph))]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleDetails() => IsExpanded = !IsExpanded;

    private PriceLines BuildLines(double chaos, bool signed)
    {
        var value = Math.Abs(chaos);
        var hasDivine = _divineInChaos > 0 && double.IsFinite(_divineInChaos);
        if (hasDivine && value >= _divineInChaos)
        {
            return new PriceLines(
                FormatValue(chaos / _divineInChaos, signed),
                FormatValue(chaos, signed),
                EconomyMarketRow.DivineOrbIconUri,
                EconomyMarketRow.ChaosOrbIconUri,
                true);
        }

        return new PriceLines(
            FormatValue(chaos, signed),
            hasDivine ? FormatValue(chaos / _divineInChaos, signed) : string.Empty,
            EconomyMarketRow.ChaosOrbIconUri,
            hasDivine ? EconomyMarketRow.DivineOrbIconUri : string.Empty,
            hasDivine);
    }

    private string FormatEach(double chaos)
    {
        if (_divineInChaos > 0 && double.IsFinite(_divineInChaos) && chaos >= _divineInChaos)
        {
            return EconomyMarketRow.FormatCurrency(chaos / _divineInChaos) + " div each";
        }

        return EconomyMarketRow.FormatCurrency(chaos) + " chaos each";
    }

    private static string FormatValue(double value, bool signed)
    {
        if (!signed)
        {
            return EconomyMarketRow.FormatCurrency(Math.Abs(value));
        }

        var prefix = value > 0 ? "+" : value < 0 ? "-" : string.Empty;
        return prefix + EconomyMarketRow.FormatCurrency(Math.Abs(value));
    }

    private static string FormatSignedPercent(double percent) =>
        (percent > 0 ? "+" : string.Empty) + percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

/// <summary>One text/image segment in a flip route.</summary>
public sealed class EconomyEntityToken
{
    public EconomyEntityToken(string text, string image = "")
    {
        Text = text;
        Image = image;
    }

    public string Text { get; }
    public string Image { get; }
    public bool HasImage => !string.IsNullOrWhiteSpace(Image);
}

/// <summary>In-pair spread row, derived entirely from Faustus hourly data.</summary>
public sealed class EconomyOpportunityRow
{
    public EconomyOpportunityRow(
        EconomyFlipOpportunity opportunity,
        Func<string, EconomyCatalogItem> resolveDisplayItem,
        EconomyItemColumnMetrics columnMetrics)
    {
        ArgumentNullException.ThrowIfNull(opportunity);
        ArgumentNullException.ThrowIfNull(resolveDisplayItem);

        Opportunity = opportunity;
        ColumnMetrics = columnMetrics;
        Title = opportunity.Title;
        Route = opportunity.Route;
        var itemIds = opportunity.Key.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var items = itemIds.Select(resolveDisplayItem).ToArray();
        TitleEntities = items.Length > 0
            ? BuildEntityTokens(items, opportunity.Title, " ↔ ", "↔")
            : new[] { new EconomyEntityToken(opportunity.Title) };
        MarginText = opportunity.MarginPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        BuyText = FormatRate(opportunity.BuyRate);
        SellText = FormatRate(opportunity.SellRate);
        QuoteImage = items.Length > 1 ? items[1].Image : string.Empty;
        HasQuoteImage = !string.IsNullOrWhiteSpace(QuoteImage);
        HoursSeenText = opportunity.HoursSeen + " h";
        VolumeText = EconomyMarketRow.FormatVolume(opportunity.VolumeChaosPerHour) + " c/h";
        DetailText = items.Length > 1 && opportunity.BuyRate > 0 && opportunity.SellRate > 0
            ? $"Buy 1 {items[0].Name} for {BuyText} {items[1].Name}; sell 1 {items[0].Name} for {SellText} {items[1].Name}. {opportunity.Detail}"
            : opportunity.Detail;
    }

    public EconomyFlipOpportunity Opportunity { get; }
    public EconomyItemColumnMetrics ColumnMetrics { get; }
    public string Title { get; }
    public IReadOnlyList<EconomyEntityToken> TitleEntities { get; }
    public string Route { get; }
    public string MarginText { get; }
    public int MarginPercent => (int)Math.Round(Opportunity.MarginPercent);
    public string BuyText { get; }
    public string SellText { get; }
    public string QuoteImage { get; }
    public bool HasQuoteImage { get; }
    public string HoursSeenText { get; }
    public string VolumeText { get; }
    public string DetailText { get; }

    private static string FormatRate(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            return "—";
        }

        if (value >= 1000)
        {
            return value.ToString("N0", CultureInfo.InvariantCulture);
        }

        if (value >= 1)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        return value >= 0.01
            ? value.ToString("0.####", CultureInfo.InvariantCulture)
            : value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<EconomyEntityToken> BuildEntityTokens(
        IReadOnlyList<EconomyCatalogItem> items,
        string displayText,
        string sourceSeparator,
        string tokenSeparator)
    {
        var names = displayText.Split(sourceSeparator, StringSplitOptions.None);
        if (names.Length != items.Count || string.IsNullOrWhiteSpace(displayText))
        {
            names = items.Select(item => item.Name).ToArray();
        }

        var tokens = new List<EconomyEntityToken>(items.Count * 2 - 1);
        for (var index = 0; index < items.Count; index++)
        {
            tokens.Add(new EconomyEntityToken(names[index].Trim(), items[index].Image));
            if (index < items.Count - 1)
            {
                tokens.Add(new EconomyEntityToken(tokenSeparator));
            }
        }

        return tokens;
    }
}
