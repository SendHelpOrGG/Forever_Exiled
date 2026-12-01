namespace ForeverExiled.Core.Models;

/// <summary>
/// One league snapshot as advertised by poe.ninja's <c>index-state</c> endpoint.
/// Every builds request is pinned to a <see cref="Version"/> hash, which rotates
/// whenever poe.ninja re-snapshots the ladder.
/// </summary>
public sealed class LeagueInfo
{
    public string Name { get; set; } = string.Empty;

    /// <summary>URL slug used by poe.ninja, e.g. <c>allflame</c>.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Snapshot name passed as the <c>overview</c> query parameter.</summary>
    public string SnapshotName { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Type { get; set; } = "exp";

    public bool IsChallenge { get; set; }

    public bool IsHardcore { get; set; }

    public bool IsSsf { get; set; }

    public bool IsRuthless { get; set; }

    public string PassiveTree { get; set; } = string.Empty;

    public List<string> TimeMachineLabels { get; set; } = new();

    public string DisplayName => Name;
}

/// <summary>A share of builds belonging to a single class / ascendancy.</summary>
public sealed class ClassShare
{
    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }

    public double Percent { get; set; }
}

/// <summary>A single build (character) reference taken from the ladder rows.</summary>
public sealed class BuildRef
{
    public string Name { get; set; } = string.Empty;

    public string Account { get; set; } = string.Empty;

    public string ClassName { get; set; } = string.Empty;

    public string MainSkill { get; set; } = string.Empty;

    public int Level { get; set; }

    public double Dps { get; set; }

    public string League { get; set; } = string.Empty;

    /// <summary>
    /// The character page as the ladder printed it, verbatim. It is the only spelling known to resolve:
    /// the site's own links carry an account id after the account (<c>name-1234</c>) that cannot be
    /// rebuilt from the row's text, and a URL assembled without it is a 404 whose page still renders -
    /// so the read fails as "no data" rather than as "not found".
    /// </summary>
    public string PagePath { get; set; } = string.Empty;

    /// <summary>Number of cluster jewels the character runs (0 when not sampled yet).</summary>
    public int ClusterJewelCount { get; set; }

    /// <summary>True once this character's sheet has been read, so its jewels are counted.</summary>
    public bool Sampled { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Account) ? Name : $"{Name} ({Account})";
}

/// <summary>Aggregated statistics for one main skill.</summary>
public sealed class SkillStat
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Number of ladder characters whose main skill is this gem.</summary>
    public int BuildCount { get; set; }

    /// <summary>Share of all ladder characters, 0-100.</summary>
    public double PopularityPercent { get; set; }

    public double AverageDps { get; set; }

    public double PeakDps { get; set; }

    /// <summary>
    /// Set when the site published no DPS for this skill and the figures were taken from the
    /// gem it belongs to - "Vaal Reap" is measured as "Reap". The UI has to say so: a borrowed
    /// number presented as this skill's own would be a lie.
    /// </summary>
    public string DpsFromSkill { get; set; } = string.Empty;

    public bool HasBorrowedDps => DpsFromSkill.Length > 0;

    public double MedianDps { get; set; }

    /// <summary>Damage type used for colouring the UI (fire, cold, lightning, chaos, physical).</summary>
    public string DamageType { get; set; } = string.Empty;

    public List<ClassShare> Classes { get; set; } = new();

    /// <summary>Top builds by DPS for this skill; the cluster-jewel sampler walks this list.</summary>
    public List<BuildRef> TopBuilds { get; set; } = new();

    /// <summary>
    /// The notables this gem's builds run, counted by poe.ninja over every build of the gem rather
    /// than over the handful the sampler opens. Empty when the site published none for this skill, in
    /// which case the surfaces fall back to the sample and say so.
    /// </summary>
    public List<LadderNotable> LadderNotables { get; set; } = new();

    /// <summary>The builds those counts are of — the gem's whole ladder, not the sample.</summary>
    public int LadderBuilds { get; set; }

    /// <summary>
    /// How many builds the counts were actually read from, when they came from reading the ladder's
    /// character pages rather than from a ranking the site printed. The shares are of this number;
    /// the sentence under the card names the ladder, and this is the part of it that was looked at.
    /// </summary>
    public int LadderReadBuilds { get; set; }

    /// <summary>
    /// The snapshot version the counts were taken from. poe.ninja retires a version when it
    /// re-snapshots, so a stale snapshot's census has to be asked for against the live one instead;
    /// the panel then says "live ladder" beside figures that describe a newer ladder than the rail.
    /// </summary>
    public string LadderVersion { get; set; } = string.Empty;

    public bool HasLadderNotables => LadderNotables.Count > 0 && LadderBuilds > 0;

    public string TopClass => Classes.Count > 0 ? Classes[0].Name : string.Empty;

    public double TopClassPercent => Classes.Count > 0 ? Classes[0].Percent : 0;
}
