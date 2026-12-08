using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// Turns a raw snapshot (ladder statistics + sampled characters) into the aggregates the
/// UI renders: per-skill cluster combinations for each size, and league-wide statistics.
/// All grouping happens on the client so results stay reproducible and exportable.
/// </summary>
public sealed class MetaAnalyzer
{
    public MetaAnalysis Analyze(SnapshotDocument snapshot, double? minPopularityPercent = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var minimum = minPopularityPercent ?? snapshot.MinPopularityPercent;

        // the same slack the sync uses: a gem's share is rebuilt from a rounded count, so one the page
        // prints at exactly the floor is stored a hair under it, and a strict comparison here drops the
        // 1% gems the 1% setting asked for
        var skills = snapshot.Skills
            .Where(s => s.PopularityPercent + 0.05 >= minimum)
            .OrderByDescending(s => s.AverageDps)
            .ThenByDescending(s => s.BuildCount)
            .ToList();

        var characters = snapshot.Characters;
        var profiles = new List<SkillClusterProfile>();

        // only builds that belong to a tracked top-N set feed the statistics: the snapshot keeps
        // every character ever read, so an earlier, deeper run can leave characters behind that
        // are no longer among a skill's ranked builds
        var scoped = new List<CharacterSnapshot>();

        foreach (var skill in skills)
        {
            var owned = characters
                .Where(c => string.Equals(c.MainSkill, skill.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var builds = ScopeToTracked(skill, owned);
            scoped.AddRange(builds);
            profiles.Add(BuildProfile(skill, builds));
        }

        return new MetaAnalysis
        {
            Snapshot = snapshot,
            Skills = skills,
            Profiles = profiles,
            Global = BuildGlobalStats(snapshot, skills, scoped, profiles),
            Ladder = BuildLadder(snapshot, skills, characters),
            // the same scoped builds the cluster cards are measured against: a build read in an earlier,
            // deeper run whose gem has since moved off the ranking is not a build this screen may count
            WatchersEyes = BuildWatchersEyes(skills, scoped),
        };
    }

    /// <summary>
    /// The builds a skill's statistics may be drawn from: its tracked top builds and nothing else.
    ///
    /// The snapshot keeps characters across syncs, so builds read in an earlier, deeper run stay
    /// on disk after the ranking moves on. Counting them as samples is how a card could read
    /// "52 of 40": the numerator was "everything ever read for this skill" while the denominator
    /// was "the top builds right now". A rate that cannot exceed 100% must be drawn from one set.
    ///
    /// When the ladder produced no ranked builds for a skill there is nothing to scope to, so the
    /// previously sampled builds are used as they are.
    /// </summary>
    private static List<CharacterSnapshot> ScopeToTracked(SkillStat skill, List<CharacterSnapshot> owned)
    {
        if (skill.TopBuilds.Count == 0)
        {
            return owned;
        }

        var tracked = new HashSet<string>(
            skill.TopBuilds.Select(build => $"{build.Account}/{build.Name}"),
            StringComparer.OrdinalIgnoreCase);

        return owned.Where(character => tracked.Contains(character.Key)).ToList();
    }

    private static SkillClusterProfile BuildProfile(SkillStat skill, List<CharacterSnapshot> builds)
    {
        var sampledKeys = new HashSet<string>(builds.Select(b => b.Key), StringComparer.OrdinalIgnoreCase);
        var pending = skill.TopBuilds.Count(b => !sampledKeys.Contains($"{b.Account}/{b.Name}"));
        var adopters = CountAdopters(builds);

        return new SkillClusterProfile
        {
            Skill = skill.Name,
            SampledBuilds = builds.Count,
            TrackedBuilds = skill.TopBuilds.Count,
            PendingBuilds = pending,
            BuildsWithJewels = builds.Count(build => build.HasClusterJewels),
            // each size's shares are of the builds that run that size: a medium jewel build is the
            // only kind of build that could have run a medium combination
            Large = BuildCombos(builds, ClusterSize.Large, adopters[ClusterSize.Large], includeSkills: false),
            Medium = BuildCombos(builds, ClusterSize.Medium, adopters[ClusterSize.Medium], includeSkills: false),
            Small = BuildCombos(builds, ClusterSize.Small, adopters[ClusterSize.Small], includeSkills: false),
            SizeMix = BuildSizeMix(builds),
            Notables = BuildNotableStats(builds, adopters),
            AnalyzedAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>
    /// How many of these builds wear at least one jewel of each size. The denominators of every
    /// share the app prints: a build with no medium jewel could not have run a medium combination,
    /// so counting it there made five players who all run the same jewel read as 10%.
    /// </summary>
    private static Dictionary<ClusterSize, int> CountAdopters(IReadOnlyList<CharacterSnapshot> builds)
    {
        var adopters = new Dictionary<ClusterSize, int>();

        foreach (var size in new[] { ClusterSize.Large, ClusterSize.Medium, ClusterSize.Small })
        {
            adopters[size] = builds.Count(build => build.ClusterJewels.Any(jewel => jewel.Size == size));
        }

        return adopters;
    }

    private static GlobalStats BuildGlobalStats(
        SnapshotDocument snapshot,
        List<SkillStat> skills,
        List<CharacterSnapshot> characters,
        List<SkillClusterProfile> profiles)
    {
        var stats = new GlobalStats
        {
            TotalBuildsInLeague = snapshot.TotalBuildsInLeague,
            SkillsTracked = skills.Count,
            CharactersSampled = characters.Count,
            BuildsWithJewels = characters.Count(character => character.HasClusterJewels),
            JewelsCatalogued = characters.Sum(c => c.ClusterJewels.Count),
        };

        var comboKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var character in characters)
        {
            foreach (var jewel in character.ClusterJewels)
            {
                comboKeys.Add(jewel.ComboKey);
            }
        }

        stats.CombosFound = comboKeys.Count;

        // the whole league is counted the same way the per-skill lists are: shares are of the builds
        // that run that size, not of every character the snapshot happens to hold
        var adopters = CountAdopters(characters);
        var large = BuildCombos(characters, ClusterSize.Large, adopters[ClusterSize.Large], includeSkills: true);
        var medium = BuildCombos(characters, ClusterSize.Medium, adopters[ClusterSize.Medium], includeSkills: true);
        var combined = large.Concat(medium)
            .OrderByDescending(c => c.BuildCount)
            .ThenByDescending(c => c.PercentOfBuilds)
            .ThenByDescending(c => c.AverageDps)
            .ToList();

        stats.TopCombos = combined.Take(12).ToList();
        stats.LeaderCombo = combined.FirstOrDefault();

        stats.TopNotables = BuildNotableStats(characters, adopters);
        stats.SizeMix = BuildSizeMix(characters);

        stats.ClassMix = characters
            .Where(c => c.ClassName.Length > 0)
            .GroupBy(c => c.ClassName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ClassShare
            {
                Name = g.First().ClassName,
                Count = g.Count(),
                Percent = characters.Count > 0 ? g.Count() * 100.0 / characters.Count : 0,
            })
            .OrderByDescending(c => c.Count)
            .ToList();

        stats.TopDpsBuilds = characters
            .OrderByDescending(c => c.Dps)
            .Take(12)
            .Select(ToBuildRef)
            .ToList();

        if (stats.TopDpsBuilds.Count == 0)
        {
            stats.TopDpsBuilds = skills
                .SelectMany(s => s.TopBuilds)
                .OrderByDescending(b => b.Dps)
                .Take(12)
                .ToList();
        }

        stats.CoveragePercent = profiles.Count == 0
            ? 0
            : profiles.Count(p => p.SampledBuilds > 0) * 100.0 / profiles.Count;

        return stats;
    }

    private static List<BuildRef> BuildLadder(
        SnapshotDocument snapshot,
        List<SkillStat> skills,
        List<CharacterSnapshot> characters)
    {
        // every build the app is using: the characters it has read, plus the top-DPS ladder
        // rows it picked to sample. Showing only the first group is how the Ladder tab ended
        // up looking like the sample rather than the selection.
        var sampled = characters
            .OrderByDescending(c => c.Dps)
            .Select(ToBuildRef)
            .ToList();

        var seen = new HashSet<string>(
            sampled.Select(b => $"{b.Account}/{b.Name}"),
            StringComparer.OrdinalIgnoreCase);

        // the top of each skill's ladder page - the builds the sampler actually picks from -
        // rather than all forty per skill, which would bury the list
        var picks = skills
            .SelectMany(s => s.TopBuilds.Take(12))
            .Where(b => !string.IsNullOrWhiteSpace(b.Name))
            .Where(b => seen.Add($"{b.Account}/{b.Name}"))
            .ToList();

        return sampled
            .Concat(picks)
            .OrderByDescending(b => b.Dps)
            .ToList();
    }

    private static BuildRef ToBuildRef(CharacterSnapshot character) => new()
    {
        Name = character.Name,
        Account = character.Account,
        ClassName = character.ClassName,
        MainSkill = character.MainSkill,
        Level = character.Level,
        Dps = character.Dps,
        League = character.League,
        ClusterJewelCount = character.ClusterJewels.Count,
        Sampled = true,
    };

    private static List<ClusterCombo> BuildCombos(
        IReadOnlyList<CharacterSnapshot> builds,
        ClusterSize size,
        int denominator,
        bool includeSkills)
    {
        var groups = new Dictionary<string, ComboAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var build in builds)
        {
            var seenInBuild = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var jewel in build.ClusterJewels)
            {
                if (jewel.Size != size || !seenInBuild.Add(jewel.ComboKey))
                {
                    continue;
                }

                if (!groups.TryGetValue(jewel.ComboKey, out var accumulator))
                {
                    accumulator = new ComboAccumulator(jewel);
                    groups[jewel.ComboKey] = accumulator;
                }

                accumulator.Add(build, jewel);
            }
        }

        return groups.Values
            .Select(g => g.ToCombo(size, denominator, includeSkills))
            .OrderByDescending(c => c.BuildCount)
            .ThenByDescending(c => c.PercentOfBuilds)
            .ThenByDescending(c => c.AverageDps)
            .ToList();
    }

    /// <summary>
    /// The Watcher's Eyes report: what the auras of the sampled builds' unique jewels are worth.
    ///
    /// Every share in it is of the builds that wear one, for the reason the cluster screen learned the
    /// hard way: a build with a rare jewel in that socket could not have rolled an aura modifier, and
    /// counting it in the denominator is how two players out of five read as ten percent. The wear rate
    /// is printed beside the shares so the smaller bench is never mistaken for the whole sample.
    /// </summary>
    private static WatchersEyeReport BuildWatchersEyes(
        IReadOnlyList<SkillStat> skills,
        IReadOnlyList<CharacterSnapshot> builds)
    {
        var report = new WatchersEyeReport
        {
            BuildsRead = builds.Count(build => build.WatcherEyesRead),
            BuildsWithEye = builds.Count(build => build.HasWatcherEye),
            EyesRead = builds.Sum(build => build.WatcherEyes.Count),
            ResourceModsSeen = builds.Sum(build =>
                build.WatcherEyes.Sum(eye => eye.ResourceCount)),
            EyesWithoutMods = builds.Sum(build =>
                build.WatcherEyes.Count(eye => eye.Mods.Count == 0)),
            EyesResourceOnly = builds.Sum(build =>
                build.WatcherEyes.Count(eye => eye.Mods.Count > 0 && eye.RankedPatterns.Count == 0)),
        };

        var wearers = builds.Where(build => build.HasWatcherEye).ToList();
        if (wearers.Count == 0)
        {
            report.Skills = BuildEyeSkillRows(skills, builds);
            return report;
        }

        // ── the modifiers, one row each, a build counted once per modifier ─────────────────────
        var mods = new Dictionary<string, EyeModAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var build in wearers)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var eye in build.WatcherEyes)
            {
                foreach (var mod in eye.RankedMods)
                {
                    if (!seen.Add(mod.Pattern))
                    {
                        continue;
                    }

                    if (!mods.TryGetValue(mod.Pattern, out var accumulator))
                    {
                        accumulator = new EyeModAccumulator(mod);
                        mods[mod.Pattern] = accumulator;
                    }

                    accumulator.Add(build);
                }
            }
        }

        report.Mods = mods.Values
            .Select(accumulator => accumulator.ToStat(report.BuildsWithEye))
            .OrderByDescending(stat => stat.Count)
            .ThenBy(stat => stat.Pattern, StringComparer.OrdinalIgnoreCase)
            .Take(40)
            .ToList();

        // ── the shifts, one row per set of modifiers ──────────────────────────────────────────
        var combos = new Dictionary<string, EyeComboAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var build in wearers)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var eye in build.WatcherEyes)
            {
                // a jewel with no readable modifier is not a combination: every one of them keyed to the
                // same empty set, and the ranking opened with seventy-nine builds behind a "-"
                if (eye.RankedPatterns.Count == 0)
                {
                    continue;
                }

                if (!seen.Add(eye.ComboKey))
                {
                    continue;
                }

                if (!combos.TryGetValue(eye.ComboKey, out var accumulator))
                {
                    accumulator = new EyeComboAccumulator(eye);
                    combos[eye.ComboKey] = accumulator;
                }

                accumulator.Add(build);
            }
        }

        report.Combos = combos.Values
            .Select(accumulator => accumulator.ToCombo(report.BuildsWithEye))
            .OrderByDescending(combo => combo.BuildCount)
            .ThenByDescending(combo => combo.AverageDps)
            .ToList();

        report.Skills = BuildEyeSkillRows(skills, builds);
        return report;
    }

    /// <summary>
    /// How many builds of each tracked gem were opened and how many of them wear an eye: the strip
    /// under the header that says whether twenty pages per gem actually got read.
    /// </summary>
    private static List<WatcherEyeSkillRow> BuildEyeSkillRows(
        IReadOnlyList<SkillStat> skills,
        IReadOnlyList<CharacterSnapshot> builds)
    {
        var rows = new List<WatcherEyeSkillRow>();

        foreach (var skill in skills)
        {
            // every gem the character was sampled for, not the one skill it happens to be filed under:
            // a build in the top twenty of two gems is one character and two coverage rows, and
            // counting it once made a twenty-build sample read as thirteen
            var owned = builds
                .Where(build => build.SampledFor.Count > 0
                    ? build.SampledFor.Contains(skill.Name, StringComparer.OrdinalIgnoreCase)
                    : string.Equals(build.MainSkill, skill.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            rows.Add(new WatcherEyeSkillRow
            {
                Skill = skill.Name,
                BuildsRead = owned.Count(build => build.WatcherEyesRead),
                BuildsWithEye = owned.Count(build => build.HasWatcherEye),
                EyesRead = owned.Sum(build => build.WatcherEyes.Count),
            });
        }

        return rows
            .OrderByDescending(row => row.BuildsWithEye)
            .ThenByDescending(row => row.BuildsRead)
            .ThenBy(row => row.Skill, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>One modifier's builds, and one printed line to show it by.</summary>
    private sealed class EyeModAccumulator
    {
        private readonly WatcherMod _sample;
        private readonly HashSet<string> _builds = new(StringComparer.OrdinalIgnoreCase);

        public EyeModAccumulator(WatcherMod sample) => _sample = sample;

        public void Add(CharacterSnapshot build) => _builds.Add(build.Key);

        public WatcherModStat ToStat(int denominator) => new()
        {
            Pattern = _sample.Pattern,
            Sample = _sample.Text,
            Aura = _sample.Aura,
            Count = _builds.Count,
            Percent = denominator > 0 ? _builds.Count * 100.0 / denominator : 0,
        };
    }

    /// <summary>One set of modifiers' builds, and the best build that runs it.</summary>
    private sealed class EyeComboAccumulator
    {
        private readonly WatcherEye _sample;
        private readonly HashSet<string> _builds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _skills = new(StringComparer.OrdinalIgnoreCase);

        public EyeComboAccumulator(WatcherEye sample) => _sample = sample;

        public double DpsSum { get; private set; }

        public double PeakDps { get; private set; }

        public string TopBuildName { get; private set; } = string.Empty;

        public string TopBuildAccount { get; private set; } = string.Empty;

        public string TopBuildClass { get; private set; } = string.Empty;

        public int TopBuildLevel { get; private set; }

        public string TopBuildSkill { get; private set; } = string.Empty;

        public void Add(CharacterSnapshot build)
        {
            if (!_builds.Add(build.Key))
            {
                return;
            }

            DpsSum += build.Dps;

            if (build.Dps >= PeakDps)
            {
                PeakDps = build.Dps;
                TopBuildName = build.Name;
                TopBuildAccount = build.Account;
                TopBuildClass = build.ClassName;
                TopBuildLevel = build.Level;
                TopBuildSkill = build.MainSkill;
            }

            if (build.MainSkill.Length > 0)
            {
                _skills[build.MainSkill] = _skills.GetValueOrDefault(build.MainSkill) + 1;
            }
        }

        public WatcherEyeCombo ToCombo(int denominator)
        {
            var combo = new WatcherEyeCombo
            {
                Mods = _sample.RankedPatterns,
                Label = _sample.ComboLabel,
                Auras = _sample.Auras,
                BuildCount = _builds.Count,
                PercentOfEyeBuilds = denominator > 0 ? _builds.Count * 100.0 / denominator : 0,
                AverageDps = _builds.Count > 0 ? DpsSum / _builds.Count : 0,
                PeakDps = PeakDps,
                TopBuildName = TopBuildName,
                TopBuildAccount = TopBuildAccount,
                TopBuildClass = TopBuildClass,
                TopBuildLevel = TopBuildLevel,
                TopBuildSkill = TopBuildSkill,
                Representative = _sample,
            };

            combo.Skills = _skills
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .Select(pair => pair.Key)
                .ToList();

            return combo;
        }
    }

    private static List<NotableStat> BuildNotableStats(
        IReadOnlyList<CharacterSnapshot> builds,
        IReadOnlyDictionary<ClusterSize, int> adopters)
    {
        var counts = new Dictionary<string, (ClusterSize Size, HashSet<string> Builds)>(StringComparer.OrdinalIgnoreCase);

        foreach (var build in builds)
        {
            foreach (var jewel in build.ClusterJewels)
            {
                foreach (var notable in jewel.Notables)
                {
                    var key = $"{jewel.Size}|{notable}";
                    if (!counts.TryGetValue(key, out var entry))
                    {
                        entry = (jewel.Size, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        counts[key] = entry;
                    }

                    entry.Builds.Add(build.Key);
                }
            }
        }

        return counts
            .Select(pair => new NotableStat
            {
                Name = pair.Key[(pair.Key.IndexOf('|') + 1)..],
                Size = pair.Value.Size,
                Count = pair.Value.Builds.Count,
                Percent = adopters.TryGetValue(pair.Value.Size, out var run)
                          && run > 0
                    ? pair.Value.Builds.Count * 100.0 / run
                    : 0,
            })
            .OrderByDescending(n => n.Count)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .ToList();
    }

    private static List<SizeShare> BuildSizeMix(IReadOnlyList<CharacterSnapshot> builds)
    {
        var result = new List<SizeShare>();

        foreach (var size in new[] { ClusterSize.Large, ClusterSize.Medium, ClusterSize.Small })
        {
            var count = builds.Count(b => b.ClusterJewels.Any(j => j.Size == size));
            result.Add(new SizeShare
            {
                Size = size,
                Count = count,
                Percent = builds.Count > 0 ? count * 100.0 / builds.Count : 0,
            });
        }

        return result;
    }

    private sealed class ComboAccumulator
    {
        private readonly ClusterJewel _sample;
        private readonly Dictionary<string, int> _passives = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _grants = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, int> _effects = new();
        private readonly Dictionary<string, int> _skills = new(StringComparer.OrdinalIgnoreCase);

        public ComboAccumulator(ClusterJewel sample) => _sample = sample;

        public int BuildCount { get; private set; }

        public double DpsSum { get; private set; }

        public double PeakDps { get; private set; }

        public string TopBuildName { get; private set; } = string.Empty;

        public string TopBuildAccount { get; private set; } = string.Empty;

        public string TopBuildClass { get; private set; } = string.Empty;

        public int TopBuildLevel { get; private set; }

        public void Add(CharacterSnapshot build, ClusterJewel jewel)
        {
            BuildCount++;
            DpsSum += build.Dps;

            if (build.Dps >= PeakDps)
            {
                PeakDps = build.Dps;
                TopBuildName = build.Name;
                TopBuildAccount = build.Account;
                TopBuildClass = build.ClassName;
                TopBuildLevel = build.Level;
            }

            var passives = jewel.Passives.HasValue
                ? $"{jewel.Passives.Value} passives"
                : "unknown passives";
            _passives[passives] = _passives.GetValueOrDefault(passives) + 1;

            if (jewel.GrantType.Length > 0)
            {
                _grants[jewel.GrantType] = _grants.GetValueOrDefault(jewel.GrantType) + 1;
            }

            if (jewel.EffectPercent > 0)
            {
                _effects[jewel.EffectPercent] = _effects.GetValueOrDefault(jewel.EffectPercent) + 1;
            }

            if (build.MainSkill.Length > 0)
            {
                _skills[build.MainSkill] = _skills.GetValueOrDefault(build.MainSkill) + 1;
            }
        }

        public ClusterCombo ToCombo(ClusterSize size, int denominator, bool includeSkills)
        {
            var combo = new ClusterCombo
            {
                Size = size,
                Notables = _sample.Notables.ToList(),
                Label = _sample.ComboLabel,
                BuildCount = BuildCount,
                PercentOfBuilds = denominator > 0 ? BuildCount * 100.0 / denominator : 0,
                AverageDps = BuildCount > 0 ? DpsSum / BuildCount : 0,
                PeakDps = PeakDps,
                TopBuildName = TopBuildName,
                TopBuildAccount = TopBuildAccount,
                TopBuildClass = TopBuildClass,
                TopBuildLevel = TopBuildLevel,
                GrantType = _grants.Count > 0 ? _grants.MaxBy(kv => kv.Value).Key : _sample.GrantType,
                PassivesLabel = _passives.Count > 0 ? _passives.MaxBy(kv => kv.Value).Key : "unknown passives",
                EffectPercent = _effects.Count > 0 ? _effects.MaxBy(kv => kv.Value).Key : 0,
                Slug = ClusterJewelParser.Slugify(_sample.ComboLabel),
                Representative = _sample,
            };

            if (includeSkills)
            {
                combo.Skills = _skills
                    .OrderByDescending(kv => kv.Value)
                    .Take(4)
                    .Select(kv => kv.Key)
                    .ToList();
            }

            return combo;
        }
    }
}
