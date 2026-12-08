namespace ForeverExiled.Core.Models;

/// <summary>
/// A character pulled from poe.ninja's per-character endpoint, reduced to what the
/// cluster analysis needs. Cached on disk keyed by snapshot version + account + name.
/// </summary>
public sealed class CharacterSnapshot
{
    public string Account { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ClassName { get; set; } = string.Empty;

    public string League { get; set; } = string.Empty;

    /// <summary>Main skill taken from the ladder row that referenced this character.</summary>
    public string MainSkill { get; set; } = string.Empty;

    public int Level { get; set; }

    /// <summary>DPS reported by the ladder row (poe.ninja's weighted meta DPS).</summary>
    public double Dps { get; set; }

    public long Life { get; set; }

    public long EnergyShield { get; set; }

    public bool HasClusterJewels => ClusterJewels.Count > 0;

    public List<ClusterJewel> ClusterJewels { get; set; } = new();

    /// <summary>
    /// The Watcher's Eyes this build wears, read from the same page visit as the cluster jewels above.
    /// </summary>
    public List<WatcherEye> WatcherEyes { get; set; } = new();

    /// <summary>
    /// True once this character's item tooltips were harvested. It is stored rather than derived
    /// because a build wearing no eye and a build whose page was never read both leave an empty list,
    /// and only the first of those belongs in a denominator - the other is a page to reopen.
    /// </summary>
    public bool WatcherEyesRead { get; set; }

    /// <summary>
    /// True when the page carried the character's equipped items as data, so this snapshot's answer to
    /// "which Watcher's Eye does it wear" is the page's own and not a tooltip's. Such a page needs no
    /// hover walk at all: the items, the clusters and the eye are all in the same payload.
    /// </summary>
    public bool ItemsFromPayload { get; set; }

    /// <summary>
    /// The gems whose ladder page this character was sampled off. A build can be in the top twenty of
    /// several gems, and it is one character: the eye census counts it for every gem it was found
    /// under, which is what a per-gem coverage row has to say. Empty on snapshots written before the
    /// census recorded it, where <see cref="MainSkill"/> answers for one gem only.
    /// </summary>
    public List<string> SampledFor { get; set; } = new();

    /// <summary>
    /// Which version of the item walk produced the eyes above (see CharacterPageScraper.EyeWalkVersion).
    /// A character read by an older walk - one whose selector missed the eye's tile - is re-opened
    /// rather than trusted, because "no eye" and "never looked" are the same empty list.
    /// </summary>
    public int EyeWalkVersion { get; set; }

    public bool HasWatcherEye => WatcherEyes.Count > 0;

    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.UtcNow;

    public string Key => $"{Account}/{Name}";
}

/// <summary>
/// Everything the app knows about a league at one point in time. This is both the
/// on-disk cache format and the format of the bundled offline sample, so the UI runs
/// through exactly one code path whether the data is live or sampled.
/// </summary>
public sealed class SnapshotDocument
{
    public const string SourceLive = "live";
    public const string SourceSample = "sample";

    public int SchemaVersion { get; set; } = 1;

    public string LeagueUrl { get; set; } = string.Empty;

    public string LeagueName { get; set; } = string.Empty;

    /// <summary><see cref="SourceLive"/> or <see cref="SourceSample"/>.</summary>
    public string Source { get; set; } = SourceSample;

    public string SnapshotVersion { get; set; } = string.Empty;

    /// <summary>poe.ninja's <c>overview</c> parameter for this snapshot.</summary>
    public string SnapshotName { get; set; } = string.Empty;

    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Minimum popularity (percent) a skill needs to be tracked.</summary>
    public double MinPopularityPercent { get; set; } = 1.0;

    public int TotalBuildsInLeague { get; set; }

    /// <summary>
    /// Set when the ladder came back without usable rows: the skills and their shares are
    /// real, but nothing can be sampled, so the UI says why instead of showing an empty lab.
    /// </summary>
    public string LadderWarning { get; set; } = string.Empty;

    public bool HasLadderWarning => LadderWarning.Length > 0;

    /// <summary>
    /// True when the ladder rows carried no DPS value, so build order is the site's own
    /// rather than a DPS ranking. The UI must not call that sample "top-DPS".
    /// </summary>
    public bool LadderDpsMissing { get; set; }

    /// <summary>Ladder rows the sync could read, for diagnostics.</summary>
    public int LadderRowCount { get; set; }

    /// <summary>How many of those rows carried a DPS value.</summary>
    public int LadderDpsRows { get; set; }

    /// <summary>What the search response contained, as the parser described it.</summary>
    public string LadderResponseSummary { get; set; } = string.Empty;

    public List<SkillStat> Skills { get; set; } = new();

    public List<CharacterSnapshot> Characters { get; set; } = new();

    public bool IsSample => !string.Equals(Source, SourceLive, StringComparison.OrdinalIgnoreCase);

    public CharacterSnapshot? FindCharacter(string account, string name) =>
        Characters.FirstOrDefault(c =>
            string.Equals(c.Account, account, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Cluster-jewel findings for one main skill.</summary>
public sealed class SkillClusterProfile
{
    public string Skill { get; set; } = string.Empty;

    /// <summary>
    /// Characters of this skill that were fetched and parsed - always a subset of the tracked
    /// builds below, never of "everything ever read for this skill", which is how a card ended up
    /// reporting more samples than the set it was sampling.
    /// </summary>
    public int SampledBuilds { get; set; }

    /// <summary>The builds this skill is being sampled from: its tracked top builds.</summary>
    public int TrackedBuilds { get; set; }

    /// <summary>Characters of this skill that still need a sample.</summary>
    public int PendingBuilds { get; set; }

    public List<ClusterCombo> Large { get; set; } = new();

    public List<ClusterCombo> Medium { get; set; } = new();

    public List<ClusterCombo> Small { get; set; } = new();

    /// <summary>
    /// How many of the sampled builds run at least one jewel of each size. The three
    /// shares overlap (a build can run a Large and a Medium), so they never sum to 100%.
    /// </summary>
    public List<SizeShare> SizeMix { get; set; } = new();

    /// <summary>
    /// Builds of this skill wearing at least one cluster jewel — the denominator of the "All" chip's
    /// shares, and the number the header prints beside the sample size.
    /// </summary>
    public int BuildsWithJewels { get; set; }

    /// <summary>
    /// The notables this skill's own builds put on their cluster jewels, counted the way the
    /// league-wide list counts them: a build once per notable per size, over the builds that run a
    /// jewel of that size. The panel is about one gem; a ranking of what the whole ladder wears under
    /// it read as a second, unrelated page.
    /// </summary>
    public List<NotableStat> Notables { get; set; } = new();

    /// <summary>Builds of this skill wearing a jewel of that size: the denominator of its shares.</summary>
    public int BuildsUsing(ClusterSize size) =>
        SizeMix.FirstOrDefault(share => share.Size == size)?.Count ?? 0;

    public DateTimeOffset AnalyzedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool HasData => Large.Count > 0 || Medium.Count > 0 || Small.Count > 0;

    public List<ClusterCombo> ForSize(ClusterSize size) => size switch
    {
        ClusterSize.Large => Large,
        ClusterSize.Medium => Medium,
        ClusterSize.Small => Small,
        _ => new List<ClusterCombo>(),
    };

    public ClusterCombo? Best(ClusterSize size) => ForSize(size).FirstOrDefault();
}

/// <summary>League-wide statistics computed across every sampled build.</summary>
public sealed class GlobalStats
{
    public int TotalBuildsInLeague { get; set; }

    public int SkillsTracked { get; set; }

    public int CharactersSampled { get; set; }

    /// <summary>Characters wearing at least one cluster jewel — the league lists' All-chip bench.</summary>
    public int BuildsWithJewels { get; set; }

    public int JewelsCatalogued { get; set; }

    public int CombosFound { get; set; }

    public ClusterCombo? LeaderCombo { get; set; }

    public List<ClusterCombo> TopCombos { get; set; } = new();

    public List<NotableStat> TopNotables { get; set; } = new();

    public List<SizeShare> SizeMix { get; set; } = new();

    public List<BuildRef> TopDpsBuilds { get; set; } = new();

    public List<ClassShare> ClassMix { get; set; } = new();

    /// <summary>Percent of tracked skills that already have cluster data.</summary>
    public double CoveragePercent { get; set; }
}

/// <summary>The full computed view model payload for the UI.</summary>
public sealed class MetaAnalysis
{
    public SnapshotDocument Snapshot { get; set; } = new();

    public List<SkillStat> Skills { get; set; } = new();

    public List<SkillClusterProfile> Profiles { get; set; } = new();

    public GlobalStats Global { get; set; } = new();

    public List<BuildRef> Ladder { get; set; } = new();

    /// <summary>
    /// The Watcher's Eyes tab: the aura modifiers the sampled builds' unique jewels carry, ranked
    /// over the builds that wear one. Empty until a character page has been read for its tooltips.
    /// </summary>
    public WatchersEyeReport WatchersEyes { get; set; } = new();

    public SkillStat? FindSkill(string name) =>
        Skills.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public SkillClusterProfile? FindProfile(string skill) =>
        Profiles.FirstOrDefault(p => string.Equals(p.Skill, skill, StringComparison.OrdinalIgnoreCase));
}
