namespace ForeverExiled.App.Models;

/// <summary>User preferences persisted in the app's data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Skills below this popularity share are ignored (the app's 1% rule).</summary>
    public double MinPopularityPercent { get; set; } = 1.0;

    /// <summary>
    /// Whether the unique cluster jewels (Voices, Megalomaniac) are listed alongside the rolled
    /// ones. They are not combinations anyone can craft, so a reader comparing rollable bases
    /// often wants them out - but they are also what some builds actually run.
    /// </summary>
    public bool ShowUniqueJewels { get; set; } = true;

    /// <summary>Characters to sample per skill when looking for cluster jewels.</summary>
    public int SampleDepth { get; set; } = 12;

    /// <summary>
    /// Which of the app's palettes to wear — one of the ids in Theming/ThemeCatalog, "atrium" (the
    /// app's own green) by default. Unknown ids fall back to the default rather than failing: a
    /// settings file from a build with a palette that no longer exists must still open.
    /// </summary>
    public string Theme { get; set; } = "atrium";

    /// <summary>PoE league id used to filter the local Faustus digest; empty means current softcore.</summary>
    public string EconomyLeague { get; set; } = string.Empty;

    /// <summary>Retained hourly Faustus history: 24 hours or 168 hours (seven days).</summary>
    public int EconomyHistoryHours { get; set; } = 24;

    /// <summary>Required contact in the identifying GGG User-Agent; without a valid email Economy makes no requests.</summary>
    public string ContactEmail { get; set; } = string.Empty;

    /// <summary>Opt in to animated Market row reveals; off by default for smoother large lists.</summary>
    public bool AnimateMarketRows { get; set; }

    /// <summary>Fetch the just-closed Faustus digest on the hourly schedule.</summary>
    public bool AutoRefreshEconomy { get; set; } = true;

    /// <summary>Include private leagues in the league picker when the API exposes them.</summary>
    public bool ShowPrivateLeagues { get; set; }

    /// <summary>
    /// Names of the Divination Cards shown in the Flips subtab. Null keeps the default 63-card
    /// poestash list; an empty list means every card was removed.
    /// </summary>
    public List<string>? EconomyDivinationCardNames { get; set; }

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.EconomyDivinationCardNames = EconomyDivinationCardNames is null
            ? null
            : new List<string>(EconomyDivinationCardNames);
        return clone;
    }
}
