namespace ForeverExiled.Core.Models;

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

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
