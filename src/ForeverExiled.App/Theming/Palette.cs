using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;

namespace ForeverExiled.App.Theming;

/// <summary>
/// The app's meaning-bearing colours, for the cases where one has to be computed in code
/// (per-damage-type accents, cluster-size accents, alpha ramps).
///
/// These do not move with the palette: a cold skill is cold in every theme, a large cluster jewel is
/// gold in every theme, and a failure is red in every theme. Anything that is *chrome* — a surface,
/// a line, the accent itself — is read from the installed palette instead (ThemeManager.ColorOf),
/// so it repaints with the theme.
/// </summary>
public static class Palette
{
    public static readonly Color Success = Color.FromArgb("#3FAE7A");
    public static readonly Color Warning = Color.FromArgb("#D59D40");
    public static readonly Color Danger = Color.FromArgb("#E0605E");

    public static readonly Color Cold = Color.FromArgb("#6CB8E8");
    public static readonly Color Fire = Color.FromArgb("#E8794A");
    public static readonly Color Lightning = Color.FromArgb("#E7C55E");
    public static readonly Color Chaos = Color.FromArgb("#A17FE0");
    public static readonly Color Physical = Color.FromArgb("#B6BEC8");
    public static readonly Color Minion = Color.FromArgb("#74C6A2");

    public static Color ForDamageType(string? damageType) => damageType switch
    {
        DamageTypes.Cold => Cold,
        DamageTypes.Fire => Fire,
        DamageTypes.Lightning => Lightning,
        DamageTypes.Chaos => Chaos,
        DamageTypes.Minion => Minion,
        _ => Physical,
    };

    public static Color ForClusterSize(ClusterSize size) => size switch
    {
        ClusterSize.Large => Color.FromArgb("#D59D40"),
        ClusterSize.Medium => Color.FromArgb("#4A90E2"),
        ClusterSize.Small => Color.FromArgb("#A17FE0"),
        _ => ThemeManager.ColorOf("TextMuted"),
    };

    public static string ImageForClusterSize(ClusterSize size) => size switch
    {
        ClusterSize.Large => "cluster_large.png",
        ClusterSize.Medium => "cluster_medium.png",
        ClusterSize.Small => "cluster_small.png",
        _ => "cluster_medium.png",
    };

    /// <summary>
    /// The unique cluster jewels, by the name the item carries, and the icon each one wears.
    ///
    /// The base art is not theirs: Voices is a large cluster jewel with three sockets and
    /// Megalomaniac a medium one with three notables, and the game gives both an icon of their own
    /// (purple with a gold orbit, and the blue crystal ring). A chip with no icon beside the name
    /// reads as a rolled jewel rather than a unique, which is exactly the wrong first impression.
    /// Anything not named here falls back to the cluster base art, so a new unique still gets a
    /// face rather than a hole.
    /// </summary>
    private static readonly Dictionary<string, string> UniqueArt = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Voices"] = "unique_voices.png",
        ["Megalomaniac"] = "unique_megalomaniac.png",
    };

    /// <summary>The icon for a unique cluster jewel, or an empty string for anything else.</summary>
    public static string ImageForUnique(string? itemName) =>
        UniqueArt.TryGetValue((itemName ?? string.Empty).Trim(), out var file) ? file : string.Empty;

    /// <summary>
    /// The picture of a jewel, wherever one is drawn: the combination card's art, the item card's
    /// header and foot, the chip. A named unique wears its own icon; everything else wears the
    /// cluster base plate for its size. This is the one place that decides, so a surface that draws
    /// a jewel cannot quietly pick the base art for a Voices or a Megalomaniac.
    /// </summary>
    public static string ImageForJewel(ClusterSize size, string? itemName) =>
        ImageForUnique(itemName) is { Length: > 0 } unique ? unique : ImageForClusterSize(size);

    /// <summary>
    /// Ascendancy and base-class names that have portrait art in Resources/Images
    /// (asc_&lt;name&gt;.png). Returns an empty string for anything unknown so the
    /// views can simply hide the portrait.
    /// </summary>
    private static readonly HashSet<string> AscendancyArt = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ascendant", "Luminary", "Reliquarian", "Assassin", "Berserker", "Champion", "Chieftain",
        "Deadeye", "Elementalist", "Gladiator", "Guardian", "Hierophant", "Inquisitor",
        "Juggernaut", "Necromancer", "Occultist", "Pathfinder", "Raider", "Saboteur", "Slayer",
        "Trickster", "Warden", "Duelist", "Marauder", "Ranger", "Scion", "Shadow", "Templar",
        "Witch",
    };

    /// <summary>
    /// Which class each ascendancy descends from. A league can hand back an ascendancy newer than
    /// the portraits this build ships, and the chip showed a name with no face at all. Every
    /// ascendancy in this table has a plate of its own today — Reliquarian (3.28) and Luminary (3.29)
    /// are the two that arrived without one — so the fallback is for whatever the next league adds:
    /// it keeps the row whole while the label still names the ascendancy, and a name missing even
    /// here still prints its text, because the portrait is the only thing hidden when art is missing.
    /// </summary>
    private static readonly Dictionary<string, string> BaseClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Juggernaut"] = "Marauder", ["Berserker"] = "Marauder", ["Chieftain"] = "Marauder",
        ["Deadeye"] = "Ranger", ["Raider"] = "Ranger", ["Pathfinder"] = "Ranger", ["Warden"] = "Ranger",
        ["Necromancer"] = "Witch", ["Occultist"] = "Witch", ["Elementalist"] = "Witch",
        ["Slayer"] = "Duelist", ["Gladiator"] = "Duelist", ["Champion"] = "Duelist",
        ["Assassin"] = "Shadow", ["Saboteur"] = "Shadow", ["Trickster"] = "Shadow",
        ["Inquisitor"] = "Templar", ["Hierophant"] = "Templar", ["Guardian"] = "Templar",
        ["Ascendant"] = "Scion", ["Reliquarian"] = "Scion", ["Luminary"] = "Scion",
    };

    public static string ImageForAscendancy(string? className)
    {
        var name = (className ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return string.Empty;
        }

        if (AscendancyArt.Contains(name))
        {
            return "asc_" + name.ToLowerInvariant() + ".png";
        }

        return BaseClasses.TryGetValue(name, out var baseClass)
            ? "asc_" + baseClass.ToLowerInvariant() + ".png"
            : string.Empty;
    }

    /// <summary>The class behind an ascendancy, for the art fallback; empty when it is not one.</summary>
    public static string BaseClassOf(string? ascendancy) =>
        BaseClasses.TryGetValue((ascendancy ?? string.Empty).Trim(), out var baseClass)
            ? baseClass
            : string.Empty;

    public static Color Alpha(Color color, float alpha) => color.WithAlpha(alpha);
}
