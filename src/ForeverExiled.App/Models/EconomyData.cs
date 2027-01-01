namespace ForeverExiled.App.Models;

/// <summary>One public league offered by the economy settings picker.</summary>
public sealed record EconomyLeague(string Id, string Name, string Category, bool IsCurrent, bool IsPrivate = false)
{
    public string DisplayName => Id.Length == 0 ? Name : IsCurrent ? Name + " · current" : Name;
}

/// <summary>A catalog item joined to the identifiers used by the currency-exchange digest.</summary>
public sealed record EconomyCatalogItem(
    string Metadata,
    string TradeId,
    string Name,
    string Image,
    string Category,
    int StackSize = 1,
    string Reward = "",
    string RewardTradeId = "",
    string RewardCategory = "",
    int RewardCount = 1);

/// <summary>One hourly public digest. Its markets contain observations for every league.</summary>
public sealed record CurrencyExchangeDigest(
    long Hour,
    long NextChangeId,
    DateTimeOffset FetchedAt,
    IReadOnlyList<CurrencyExchangeMarket> Markets);

/// <summary>
/// A traded pair from one digest. Rates are normalized as units of B received for one unit of A;
/// volumes are item counts, not chaos values.
/// </summary>
public sealed record CurrencyExchangeMarket(
    string League,
    string ItemA,
    string ItemB,
    double VolumeA,
    double VolumeB,
    double LowRateAToB,
    double HighRateAToB)
{
    public double TotalVolume => Math.Max(0, VolumeA) + Math.Max(0, VolumeB);
}

/// <summary>A digest item with a Chaos price when a conversion path exists in retained history.</summary>
public sealed record EconomyPricePoint(
    string Metadata,
    string Name,
    string Image,
    string Category,
    double Chaos,
    double Divine,
    double VolumeChaosPerHour,
    IReadOnlyList<double> Sparkline,
    double ChangePercent,
    bool NeedsTradeSearch = false,
    bool IsTradedInLatestHour = true)
{
    /// <summary>False when the digest has volume but no Chaos conversion path in the retained history.</summary>
    public bool HasPriceHistory { get; init; } = true;

    /// <summary>Most recent Chaos price in retained history, shown with a STALE marker when the latest hour had no trade.</summary>
    public double LastKnownChaos { get; init; }

    /// <summary>Most recent Divine price in retained history, using the latest Divine/Chaos rate.</summary>
    public double LastKnownDivine { get; init; }
}

/// <summary>A Faustus-only divination-card flip row; reward-side pricing is deliberately absent.</summary>
public sealed record EconomyDivinationCardFlip(
    string Metadata,
    string Name,
    string Image,
    int StackSize,
    string Reward,
    string RewardCategory,
    double CardChaos,
    double SetCostChaos,
    double VolumeChaosPerHour,
    bool HasMarketData,
    bool NeedsTradeSearch = true,
    int RewardCount = 1,
    double RewardUnitChaos = 0,
    double RevenueChaos = 0,
    double ProfitChaos = 0,
    double MarginPercent = 0,
    bool HasRewardPrice = false,
    bool RewardTradedInLatestHour = false)
{
    /// <summary>False when the card price comes from an earlier closed hour.</summary>
    public bool CardTradedInLatestHour { get; init; } = true;
}

/// <summary>A locally detected Faustus-only in-pair spread opportunity.</summary>
public sealed record EconomyFlipOpportunity(
    string Key,
    string Title,
    string Route,
    double MarginPercent,
    int HoursSeen,
    double VolumeChaosPerHour,
    string Detail)
{
    /// <summary>Average lower observed rate: units of B received per 1 unit of A when buying A.</summary>
    public double BuyRate { get; init; }

    /// <summary>Average higher observed rate: units of B received per 1 unit of A when selling A.</summary>
    public double SellRate { get; init; }
}

/// <summary>Local icon-file coverage for the current Market rows.</summary>
public sealed record EconomyIconCoverage(
    int MarketRows,
    int RowsWithIcon,
    int RowsCached,
    int UniqueUrls,
    int UniqueUrlsCached)
{
    public int RowsMissing => Math.Max(0, RowsWithIcon - RowsCached);
    public int UniqueUrlsMissing => Math.Max(0, UniqueUrls - UniqueUrlsCached);
    public IReadOnlyList<string> MissingRowLabels { get; init; } = Array.Empty<string>();
}

/// <summary>
/// UI-ready view of the selected league and retained hourly digests. This is also the persisted
/// prices.json shape; the raw hourly files remain the source of truth for re-filtering leagues.
/// </summary>
public sealed class EconomySnapshot
{
    public string League { get; init; } = string.Empty;
    public string LeagueName { get; init; } = string.Empty;
    public int HistoryHours { get; init; } = 24;
    public long LatestHour { get; init; }
    public DateTimeOffset FetchedAt { get; init; }
    public DateTimeOffset? NextRefreshAt { get; init; }
    public double DivineInChaos { get; init; }
    public IReadOnlyList<EconomyPricePoint> Markets { get; init; } = Array.Empty<EconomyPricePoint>();
    public IReadOnlyList<EconomyDivinationCardFlip> DivinationCardFlips { get; init; } = Array.Empty<EconomyDivinationCardFlip>();
    public IReadOnlyList<EconomyFlipOpportunity> SpreadFlips { get; init; } = Array.Empty<EconomyFlipOpportunity>();
    public string Status { get; init; } = string.Empty;

    public DateTimeOffset? LatestHourStartUtc => LatestHour > 0
        ? DateTimeOffset.FromUnixTimeSeconds(LatestHour)
        : null;
}

/// <summary>Persistent catalog payload (data/static + data/items + public league list).</summary>
public sealed class EconomyCatalogDocument
{
    /// <summary>Incremented when catalog parsing, image mapping, or category semantics change.</summary>
    public int SchemaVersion { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string PatchVersion { get; set; } = string.Empty;
    public List<EconomyLeague> Leagues { get; set; } = new();
    public List<EconomyCatalogItem> Items { get; set; } = new();
}

/// <summary>Persistent refresh bookkeeping; raw digest files are indexed by their hour id.</summary>
public sealed class EconomyState
{
    public long LastHour { get; set; }
    public long NextChangeId { get; set; }
    public string League { get; set; } = string.Empty;
    public string Realm { get; set; } = "pc";
    public int HistoryHours { get; set; } = 24;
    public DateTimeOffset? NextRefreshAt { get; set; }
}
