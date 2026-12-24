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
        ChaosText = !point.IsTradedInLatestHour ? "—" : point.Chaos > 0 ? FormatCurrency(point.Chaos) : "n/a";
        DivineText = !point.IsTradedInLatestHour ? "—" :
            point.Divine > 0 ? FormatCurrency(point.Divine) : "n/a";
        ChaosIcon = ChaosOrbIconUri;
        DivineIcon = DivineOrbIconUri;
        HasChaosPrice = point.IsTradedInLatestHour && point.Chaos > 0;
        HasDivinePrice = point.IsTradedInLatestHour && point.Divine > 0;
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
                : $"{point.Name} · no Faustus trade in the latest closed hour; current price and volume are unavailable.";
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedPriceText))]
    [NotifyPropertyChangedFor(nameof(SelectedPriceIcon))]
    [NotifyPropertyChangedFor(nameof(HasSelectedPrice))]
    private bool _isDivinePrice;

    public string SelectedPriceText => IsDivinePrice ? DivineText : ChaosText;
    public string SelectedPriceIcon => IsDivinePrice ? DivineIcon : ChaosIcon;
    public bool HasSelectedPrice => IsDivinePrice ? HasDivinePrice : HasChaosPrice;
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

/// <summary>Divination-card row: Faustus can price the set, while the reward needs trade search.</summary>
public sealed partial class EconomyCardFlipRow : ObservableObject
{
    private readonly string _chaosCostText;
    private readonly string _divineCostText;
    private readonly bool _hasChaosCost;
    private readonly bool _hasDivineCost;

    public EconomyCardFlipRow(
        EconomyDivinationCardFlip flip,
        string rewardImage,
        double divineInChaos,
        EconomyItemColumnMetrics columnMetrics,
        bool isDivinePrice = true)
    {
        Flip = flip;
        ColumnMetrics = columnMetrics;
        _isDivinePrice = isDivinePrice;
        Name = flip.Name;
        Image = flip.Image;
        HasImage = !string.IsNullOrWhiteSpace(flip.Image);
        RewardImage = rewardImage;
        HasRewardImage = !string.IsNullOrWhiteSpace(rewardImage);
        StackText = flip.StackSize > 0
            ? "×" + flip.StackSize.ToString(CultureInfo.InvariantCulture)
            : "×?";
        Reward = flip.Reward;
        RewardCategory = flip.RewardCategory;
        var hasSetCost = flip.HasMarketData && flip.StackSize > 0;
        var setCostChaos = hasSetCost ? flip.SetCostChaos : 0;
        var setCostDivine = divineInChaos > 0 ? setCostChaos / divineInChaos : 0;
        _chaosCostText = !hasSetCost
            ? "—"
            : setCostChaos > 0 ? EconomyMarketRow.FormatCurrency(setCostChaos) : "n/a";
        _divineCostText = !hasSetCost
            ? "—"
            : setCostDivine > 0 ? EconomyMarketRow.FormatCurrency(setCostDivine) : "n/a";
        _hasChaosCost = hasSetCost && setCostChaos > 0;
        _hasDivineCost = hasSetCost && setCostDivine > 0;
        VolumeText = flip.HasMarketData ? EconomyMarketRow.FormatVolume(flip.VolumeChaosPerHour) : "—";
        DetailText = !flip.HasMarketData
            ? $"No Faustus trade for {flip.Name} in the latest closed hour."
            : flip.StackSize > 0
                ? $"{flip.StackSize} × {flip.Name} at {EconomyMarketRow.FormatCurrency(flip.CardChaos)} chaos each. Reward price is not requested in Faustus-only v1."
                : $"{flip.Name} traded at {EconomyMarketRow.FormatCurrency(flip.CardChaos)} chaos each, but its stack size is unavailable, so set cost cannot be calculated. Reward price is not requested in Faustus-only v1.";
        HasMarketData = flip.HasMarketData;
    }

    public EconomyDivinationCardFlip Flip { get; }
    public EconomyItemColumnMetrics ColumnMetrics { get; }
    public string Name { get; }
    public string Image { get; }
    public bool HasImage { get; }
    public string StackText { get; }
    public string Reward { get; }
    public string RewardImage { get; }
    public bool HasRewardImage { get; }
    public string RewardCategory { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CostText))]
    [NotifyPropertyChangedFor(nameof(CostIcon))]
    [NotifyPropertyChangedFor(nameof(HasCostIcon))]
    [NotifyPropertyChangedFor(nameof(CostTooltip))]
    private bool _isDivinePrice;

    /// <summary>Set cost in the currency picked by the Market Divine/Chaos switch.</summary>
    public string CostText => IsDivinePrice ? _divineCostText : _chaosCostText;
    public string CostIcon => IsDivinePrice ? EconomyMarketRow.DivineOrbIconUri : EconomyMarketRow.ChaosOrbIconUri;
    public bool HasCostIcon => IsDivinePrice ? _hasDivineCost : _hasChaosCost;
    public string CostTooltip => IsDivinePrice ? "Set cost in Divine Orbs" : "Set cost in Chaos Orbs";
    public string RevenueText => string.Empty;
    public string ProfitText => string.Empty;
    public string MarginText => string.Empty;
    public string ConfidenceText => string.Empty;
    public string VolumeText { get; }
    public string DetailText { get; }
    public bool HasMarketData { get; }
    public string TradeSearchTooltip => "Needs trade search — not requested yet";
    public string ExpandGlyph => IsExpanded ? "⌄" : "›";

    [ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(ExpandGlyph))]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleDetails() => IsExpanded = !IsExpanded;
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
        HoursSeenText = opportunity.HoursSeen + " h";
        VolumeText = EconomyMarketRow.FormatVolume(opportunity.VolumeChaosPerHour) + " c/h";
        DetailText = opportunity.Detail;
    }

    public EconomyFlipOpportunity Opportunity { get; }
    public EconomyItemColumnMetrics ColumnMetrics { get; }
    public string Title { get; }
    public IReadOnlyList<EconomyEntityToken> TitleEntities { get; }
    public string Route { get; }
    public string MarginText { get; }
    public int MarginPercent => (int)Math.Round(Opportunity.MarginPercent);
    public string HoursSeenText { get; }
    public string VolumeText { get; }
    public string DetailText { get; }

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
