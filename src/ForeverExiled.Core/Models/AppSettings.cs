namespace ForeverExiled.Core.Models;

/// <summary>User preferences persisted next to the snapshot cache.</summary>
public sealed class AppSettings
{
    public string LeagueUrl { get; set; } = "allflame";

    /// <summary>Skills below this popularity share are ignored (the app's 1% rule).</summary>
    public double MinPopularityPercent { get; set; } = 1.0;

    /// <summary>How many of the most popular skills to track per refresh.</summary>
    public int MaxSkills { get; set; } = 24;

    /// <summary>
    /// Grade each skill with its own search request (a request per skill, the site's own
    /// top 100 builds for it) instead of ranking skills from the single unfiltered ladder
    /// window. On by default: one shared page of builds cannot describe twenty skills, and
    /// a skill's DPS is only comparable to the site's column when it comes from that skill's
    /// own page. Turn it off for a cheaper refresh at the cost of partial DPS.
    /// </summary>
    public bool GradeEverySkill { get; set; } = true;

    /// <summary>
    /// Read each character from its own page (server-rendered HTML, cached, lightly limited)
    /// instead of the JSON endpoint that rate-limits a crawl. Falls back to the endpoint by
    /// itself when a page carries no item data.
    /// </summary>
    public bool PreferCharacterPages { get; set; } = true;

    /// <summary>
    /// Whether the unique cluster jewels (Voices, Megalomaniac) are listed alongside the rolled
    /// ones. They are not combinations anyone can craft, so a reader comparing rollable bases
    /// often wants them out - but they are also what some builds actually run.
    /// </summary>
    public bool ShowUniqueJewels { get; set; } = true;

    /// <summary>Characters to sample per skill when looking for cluster jewels.</summary>
    public int SampleDepth { get; set; } = 12;

    /// <summary>Minimum seconds between poe.ninja requests. Keep this civil.</summary>
    public int PacingSeconds { get; set; } = 5;

    /// <summary>
    /// Which of the app's palettes to wear — one of the ids in Theming/ThemeCatalog, "atrium" (the
    /// app's own green) by default. Unknown ids fall back to the default rather than failing: a
    /// settings file from a build with a palette that no longer exists must still open.
    /// </summary>
    public string Theme { get; set; } = "atrium";

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

/// <summary>A single progress tick from a long-running sync / sampling job.</summary>
public readonly record struct SyncProgress(
    string Phase,
    string Message,
    int Completed,
    int Total)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)Completed / Total, 0, 1);

    public static SyncProgress Idle { get; } = new("Idle", string.Empty, 0, 0);
}
