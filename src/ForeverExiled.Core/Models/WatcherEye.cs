namespace ForeverExiled.Core.Models;

/// <summary>
/// One modifier line off a Watcher's Eye, with the two things the analysis needs from it: the
/// roll taken out (so forty-two different critical strike rolls are one modifier), and the aura
/// it is conditional on.
///
/// Every modifier a Watcher's Eye can roll is conditional - "while affected by Hatred", "while
/// affected by Clarity" - which is what makes the jewel worth reading at all: it says which auras
/// a build is actually running, and how much of its power is riding on them.
///
/// <see cref="IsResource"/> marks the three implicits every Watcher's Eye prints whatever it rolls.
/// They are read and counted, but they are not what the tab ranks: they are on every jewel in the
/// sample, so they say nothing about a build, and pooling them in buried the modifiers a build takes
/// the jewel for. They are the only lines flagged, and only as a whole line.
/// </summary>
public sealed class WatcherMod
{
    /// <summary>The line as the tooltip printed it, roll and all.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The same line with every number replaced by <c>#</c> - the grouping key.</summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>The aura named after "while affected by": <c>Hatred</c>, <c>Purity of Ice</c>.</summary>
    public string Aura { get; set; } = string.Empty;

    /// <summary>
    /// True for one of the three implicits every Watcher's Eye prints - <c>x% increased maximum Energy
    /// Shield</c>, Life, Mana (x is 4 to 6) - and for nothing else. Those three are the only lines the
    /// tab leaves out of the ranking, and "not this" is not the same as "mentions life": a rolled
    /// modifier that says "Regenerate 1.15% of Life per second while affected by Vitality" is ranked.
    /// </summary>
    public bool IsResource { get; set; }
}

/// <summary>
/// A Watcher's Eye as equipped by one character: the unique jewel's own identity plus every
/// modifier line the tooltip carried.
/// </summary>
public sealed class WatcherEye
{
    public const string UniqueName = "Watcher's Eye";

    public const string BaseTypeName = "Prismatic Jewel";

    /// <summary>
    /// The fewest modifiers the jewel can roll. It rolls two or three and never fewer, so a block that
    /// yields one rolled modifier - or none - is not a jewel with nothing on it: there is no such
    /// jewel. It is a tooltip this app read badly, and the page it came from has to be read again.
    ///
    /// Rolled modifiers, not lines: every Watcher's Eye also prints the same three implicits, and those
    /// three are on every jewel in the sample. Count <see cref="RankedCount"/> against this, never
    /// <see cref="Mods"/>, or three implicits and a failed read look like a jewel.
    /// </summary>
    public const int MinimumMods = 2;

    public string ItemName { get; set; } = UniqueName;

    public string BaseType { get; set; } = BaseTypeName;

    public int? ItemLevel { get; set; }

    public bool Corrupted { get; set; }

    /// <summary>Every modifier line, resource ones included and flagged.</summary>
    public List<WatcherMod> Mods { get; set; } = new();

    /// <summary>True when a tooltip line is the unique's name rather than its base.</summary>
    public static bool IsWatcherEye(string? name) =>
        string.Equals((name ?? string.Empty).Trim(), UniqueName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The modifiers the rankings are built from: the ones that are not one of the three implicits, and
    /// the ones that name an aura. The second half of that is not decoration - every modifier this jewel
    /// rolls is conditional on an aura, so a modifier with no aura in it is text from something else
    /// that ended up in the same tooltip block, and a snapshot written before the parser said so can
    /// still be carrying those rows.
    /// </summary>
    public IEnumerable<WatcherMod> RankedMods => Mods.Where(mod => !mod.IsResource && mod.Aura.Length > 0);

    public int RankedCount => Mods.Count(mod => !mod.IsResource && mod.Aura.Length > 0);

    public int ResourceCount => Mods.Count(mod => mod.IsResource);

    /// <summary>
    /// A jewel carrying nothing but the three implicits still counts as worn - it is just not a
    /// combination. It is also not a jewel that rolled nothing: every eye prints those three, so this
    /// is a read that got the implicits and missed the rolls.
    /// </summary>
    public bool IsResourceOnly => Mods.Count > 0 && RankedCount == 0;

    public bool HasRankedMods => RankedCount > 0;

    /// <summary>The auras behind the ranked modifiers, alphabetical and distinct.</summary>
    public List<string> Auras => RankedMods
        .Select(mod => mod.Aura)
        .Where(aura => aura.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(aura => aura, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>The ranked patterns, sorted: two jewels rolling the same modifiers group together whatever order the game printed them in.</summary>
    public List<string> RankedPatterns => RankedMods
        .Select(mod => mod.Pattern)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(pattern => pattern, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Stable identity of the shift a build is taking this jewel for.</summary>
    public string ComboKey
    {
        get
        {
            var patterns = RankedPatterns;
            if (patterns.Count > 0)
            {
                return string.Join("|", patterns);
            }

            return Mods.Count > 0 ? "(resource modifiers only)" : "(no modifiers read)";
        }
    }

    public string ComboLabel
    {
        get
        {
            var patterns = RankedPatterns;
            return patterns.Count > 0
                ? string.Join(" + ", patterns)
                : Mods.Count > 0 ? "Resource modifiers only" : "No modifiers read";
        }
    }
}

/// <summary>One modifier across the sample: how many builds took a jewel for it.</summary>
public sealed class WatcherModStat
{
    public string Pattern { get; set; } = string.Empty;

    /// <summary>One printed line, roll and all, so the card can show what the pattern looks like.</summary>
    public string Sample { get; set; } = string.Empty;

    public string Aura { get; set; } = string.Empty;

    /// <summary>Builds wearing a Watcher's Eye that carries this modifier.</summary>
    public int Count { get; set; }

    /// <summary>Percent of the builds that wear a Watcher's Eye, 0-100.</summary>
    public double Percent { get; set; }
}

/// <summary>
/// One ranked shift: the modifier set a build's Watcher's Eye carries, grouped across the sample
/// the way the cluster screen groups notables into a combination.
/// </summary>
public sealed class WatcherEyeCombo
{
    public List<string> Mods { get; set; } = new();

    public string Label { get; set; } = string.Empty;

    public List<string> Auras { get; set; } = new();

    /// <summary>Builds wearing a jewel with exactly this set of ranked modifiers.</summary>
    public int BuildCount { get; set; }

    /// <summary>
    /// Percent of the builds wearing a Watcher's Eye - not of every build opened. A build with a
    /// rare jewel in that socket could not have rolled this, and counting it in the denominator is
    /// the same mistake the cluster screen had to unlearn.
    /// </summary>
    public double PercentOfEyeBuilds { get; set; }

    public double AverageDps { get; set; }

    public double PeakDps { get; set; }

    public string TopBuildName { get; set; } = string.Empty;

    public string TopBuildAccount { get; set; } = string.Empty;

    public string TopBuildClass { get; set; } = string.Empty;

    public int TopBuildLevel { get; set; }

    public string TopBuildSkill { get; set; } = string.Empty;

    /// <summary>Main skills that run this combination, most common first.</summary>
    public List<string> Skills { get; set; } = new();

    /// <summary>One jewel that carries the combination, so a card can print the item as the site does.</summary>
    public WatcherEye? Representative { get; set; }
}

/// <summary>Per-gem coverage of the eye census: how many of the builds opened wore one.</summary>
public sealed class WatcherEyeSkillRow
{
    public string Skill { get; set; } = string.Empty;

    /// <summary>Builds of this gem whose character page was opened and whose tooltips were read.</summary>
    public int BuildsRead { get; set; }

    public int BuildsWithEye { get; set; }

    public int EyesRead { get; set; }

    public double Percent => BuildsRead > 0 ? BuildsWithEye * 100.0 / BuildsRead : 0;
}

/// <summary>Everything the Watcher's Eyes tab renders, computed from the snapshot's characters.</summary>
public sealed class WatchersEyeReport
{
    /// <summary>Builds whose pages were opened and whose item tooltips were harvested.</summary>
    public int BuildsRead { get; set; }

    /// <summary>Builds wearing at least one Watcher's Eye - the denominator of every share below.</summary>
    public int BuildsWithEye { get; set; }

    /// <summary>Jewels read, not builds: a build can wear two.</summary>
    public int EyesRead { get; set; }

    /// <summary>Life / mana / energy-shield lines read and left out of the ranking.</summary>
    public int ResourceModsSeen { get; set; }

    /// <summary>
    /// Jewels carrying nothing this report could rank. A jewel the reader could not read is not stored
    /// at all any more (see <see cref="WatcherEye.MinimumMods"/>), so in a snapshot this build wrote
    /// this is zero and exists only to keep an older one honest.
    /// </summary>
    public int EyesWithoutMods { get; set; }

    /// <summary>
    /// Jewels whose every modifier was a life, mana or energy-shield line. They are worn and they are
    /// counted; they are not a combination, because the screen ranks what a build takes the jewel for
    /// and these lines answer a different question.
    /// </summary>
    public int EyesResourceOnly { get; set; }

    public double WearPercent => BuildsRead > 0 ? BuildsWithEye * 100.0 / BuildsRead : 0;

    public List<WatcherModStat> Mods { get; set; } = new();

    public List<WatcherEyeCombo> Combos { get; set; } = new();

    public List<WatcherEyeSkillRow> Skills { get; set; } = new();

    public bool HasData => BuildsRead > 0;

    public bool HasEyes => BuildsWithEye > 0;
}
