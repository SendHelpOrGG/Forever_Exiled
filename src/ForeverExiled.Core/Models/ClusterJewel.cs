namespace ForeverExiled.Core.Models;

/// <summary>Cluster jewel footprint. PoE only spawns three sizes.</summary>
public enum ClusterSize
{
    Unknown = 0,
    Small = 1,
    Medium = 2,
    Large = 3,
}

public static class ClusterSizeExtensions
{
    public static string ToLabel(this ClusterSize size) => size switch
    {
        ClusterSize.Large => "Large",
        ClusterSize.Medium => "Medium",
        ClusterSize.Small => "Small",
        _ => "Unknown",
    };

    public static string ToBaseType(this ClusterSize size) => size switch
    {
        ClusterSize.Large => "Large Cluster Jewel",
        ClusterSize.Medium => "Medium Cluster Jewel",
        ClusterSize.Small => "Small Cluster Jewel",
        _ => "Cluster Jewel",
    };
}

/// <summary>
/// A single cluster jewel as equipped by a character, reduced to the fields that
/// matter for meta analysis: size, passive count, the enchant "type line" and the
/// notable passives it grants.
/// </summary>
public sealed class ClusterJewel
{
    public ClusterSize Size { get; set; } = ClusterSize.Unknown;

    /// <summary>e.g. <c>Large Cluster Jewel</c>.</summary>
    public string BaseType { get; set; } = string.Empty;

    /// <summary>Unique name (<c>Voices</c>) or rare name; empty for magic/normal bases.</summary>
    public string ItemName { get; set; } = string.Empty;

    public string Rarity { get; set; } = string.Empty;

    /// <summary>"Adds N Passive Skills".</summary>
    public int? Passives { get; set; }

    /// <summary>"N Added Passive Skills are Jewel Sockets".</summary>
    public int JewelSockets { get; set; }

    /// <summary>"Added Small Passive Skills grant: ..." - the jewel's cluster type.</summary>
    public string GrantType { get; set; } = string.Empty;

    /// <summary>"Added Small Passive Skills have N% increased Effect".</summary>
    public int EffectPercent { get; set; }

    /// <summary>Named notables, e.g. <c>Eye to Eye</c>, <c>Repeater</c>.</summary>
    public List<string> Notables { get; set; } = new();

    /// <summary>"Added Small Passive Skills also grant: ..." lines.</summary>
    public List<string> SmallGrants { get; set; } = new();

    public bool Fractured { get; set; }

    public bool Corrupted { get; set; }

    public int? ItemLevel { get; set; }

    /// <summary>
    /// The unique cluster jewels: they carry a fixed name instead of rolled modifiers, and they
    /// are the ones a reader either wants to see or wants out of a popularity ranking - Voices
    /// is three jewel sockets, Megalomaniac is three notables, and neither is a "combination"
    /// anyone can roll.
    /// </summary>
    private static readonly string[] UniqueNames = { "Voices", "Megalomaniac" };

    public bool IsUnique =>
        string.Equals(Rarity, "unique", StringComparison.OrdinalIgnoreCase) ||
        UniqueNames.Any(unique => string.Equals(ItemName, unique, StringComparison.OrdinalIgnoreCase));

    /// <summary>Notables in a stable, case-insensitive alphabetical order.</summary>
    public string SortedNotables =>
        Notables.Count == 0
            ? string.Empty
            : string.Join(" + ", Notables.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    /// <summary>Stable identity used to group identical jewels into one combination.</summary>
    public string ComboKey
    {
        get
        {
            var notables = Notables.Count == 0
                ? (string.IsNullOrWhiteSpace(ItemName) ? "(no notables)" : ItemName)
                : SortedNotables;
            return $"{Size}|{notables}";
        }
    }

    public string ComboLabel
    {
        get
        {
            if (Notables.Count > 0)
            {
                return SortedNotables;
            }

            if (!string.IsNullOrWhiteSpace(ItemName))
            {
                return JewelSockets > 0 ? $"{ItemName} ({JewelSockets} sockets)" : ItemName;
            }

            return "No named notables";
        }
    }
}

/// <summary>
/// One ranked "cluster jewel combination" - the grouping the app is built around
/// (for example <c>Eye to Eye + Repeater</c> on a medium cluster jewel).
/// </summary>
public sealed class ClusterCombo
{
    public ClusterSize Size { get; set; }

    public List<string> Notables { get; set; } = new();

    public string Label { get; set; } = string.Empty;

    /// <summary>Builds (of the analysed sample) running this combination.</summary>
    public int BuildCount { get; set; }

    /// <summary>
    /// Percent of the builds that run a jewel of this size, 0-100 — not of every sampled build. A
    /// build with no medium cluster jewel is not a build that could have run this combination, and
    /// counting it in the denominator answered a question nobody asked: two players out of nineteen
    /// sampled reads 10.5%, when both of the five players who run a medium jewel ran exactly this.
    /// </summary>
    public double PercentOfBuilds { get; set; }

    /// <summary>Average DPS of the builds that run this combination.</summary>
    public double AverageDps { get; set; }

    public double PeakDps { get; set; }

    public string TopBuildName { get; set; } = string.Empty;

    /// <summary>
    /// The character level of that build. The study's character chip prints it ("SLAYER · LVL 97"),
    /// and the combination is the only thing the card knows, so the level travels with it.
    /// </summary>
    public int TopBuildLevel { get; set; }

    public string TopBuildAccount { get; set; } = string.Empty;

    public string TopBuildClass { get; set; } = string.Empty;

    /// <summary>Most common enchant type line across the grouped jewels.</summary>
    public string GrantType { get; set; } = string.Empty;

    /// <summary>Most common passive count, e.g. <c>4 passives</c>.</summary>
    public string PassivesLabel { get; set; } = string.Empty;

    public int EffectPercent { get; set; }

    /// <summary>Main skills that use this combination (populated for global statistics).</summary>
    public List<string> Skills { get; set; } = new();

    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// One jewel that represents the combination (the first sample seen), so the UI can
    /// show the item card - rarity, name, item level, flags - exactly as the site does.
    /// </summary>
    public ClusterJewel? Representative { get; set; }

    /// <summary>True for Voices, Megalomaniac and any other unique cluster jewel.</summary>
    public bool IsUnique => Representative?.IsUnique ?? false;
}

/// <summary>Frequency of a single notable passive across the analysed sample.</summary>
public sealed class NotableStat
{
    public string Name { get; set; } = string.Empty;

    public ClusterSize Size { get; set; }

    /// <summary>Builds (of the analysed sample) wearing this notable on a jewel of this size.</summary>
    public int Count { get; set; }

    /// <summary>Percent of the builds that run a jewel of this size, 0-100.</summary>
    public double Percent { get; set; }
}

/// <summary>
/// One notable over a skill's whole ladder, as the document counts it: the builds of that gem that run
/// it, out of every build of the gem. It carries no size because the site's own card does not have
/// one — the jewel a notable was rolled on is not part of the aggregate, so the size comes from the
/// mod tables when a surface has to answer the size chips.
/// </summary>
public sealed class LadderNotable
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Builds of the gem running this notable.</summary>
    public int Count { get; set; }
}

/// <summary>Share of the sample using each cluster size.</summary>
public sealed class SizeShare
{
    public ClusterSize Size { get; set; }

    public int Count { get; set; }

    public double Percent { get; set; }
}
