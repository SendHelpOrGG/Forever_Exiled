using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;
using Xunit;

namespace ForeverExiled.Core.Tests;

public class MetaAnalyzerTests
{
    private static ClusterJewel Jewel(ClusterSize size, params string[] notables) => new()
    {
        Size = size,
        BaseType = size.ToBaseType(),
        Notables = notables.ToList(),
        Passives = size == ClusterSize.Large ? 8 : 4,
        GrantType = "10% increased Fire Damage",
    };

    private static CharacterSnapshot Character(
        string name,
        string skill,
        double dps,
        ClusterSize? size = null,
        string[]? notables = null) => new()
    {
        Account = "acc_" + name,
        Name = name,
        ClassName = "Juggernaut",
        MainSkill = skill,
        Dps = dps,
        ClusterJewels = size is null ? new List<ClusterJewel>() : new List<ClusterJewel> { Jewel(size.Value, notables ?? new[] { "Sadist" }) },
    };

    private static SnapshotDocument Snapshot() => new()
    {
        LeagueUrl = "test",
        LeagueName = "Test",
        Source = SnapshotDocument.SourceLive,
        MinPopularityPercent = 1.0,
        TotalBuildsInLeague = 1000,
        Skills = new List<SkillStat>
        {
            new()
            {
                Name = "Molten Strike of the Zenith",
                BuildCount = 300,
                PopularityPercent = 30,
                AverageDps = 70_000_000,
                PeakDps = 425_000_000,
                DamageType = DamageTypes.Fire,
                TopBuilds = new List<BuildRef>
                {
                    new() { Name = "a", Account = "acc_a", Dps = 425_000_000 },
                    new() { Name = "b", Account = "acc_b", Dps = 300_000_000 },
                    new() { Name = "c", Account = "acc_c", Dps = 250_000_000 },
                },
            },
            new()
            {
                Name = "Winter Orb",
                BuildCount = 200,
                PopularityPercent = 20,
                AverageDps = 32_000_000,
                PeakDps = 138_000_000,
                DamageType = DamageTypes.Cold,
                TopBuilds = new List<BuildRef>(),
            },
            new()
            {
                Name = "Barely Played",
                BuildCount = 4,
                PopularityPercent = 0.4,
                AverageDps = 1_000_000,
                DamageType = DamageTypes.Physical,
            },
        },
        Characters = new List<CharacterSnapshot>
        {
            Character("a", "Molten Strike of the Zenith", 400_000_000, ClusterSize.Medium, new[] { "Sadist", "Cooked Alive" }),
            Character("b", "Molten Strike of the Zenith", 300_000_000, ClusterSize.Medium, new[] { "Cooked Alive", "Sadist" }),
            Character("c", "Molten Strike of the Zenith", 200_000_000, ClusterSize.Medium, new[] { "Sadist", "Blazing Salvo" }),
            Character("d", "Molten Strike of the Zenith", 100_000_000, ClusterSize.Large, new[] { "Devastator", "Feed the Fury", "Martial Prowess" }),
            Character("e", "Winter Orb", 130_000_000),
        },
    };

    [Fact]
    public void Drops_skills_below_the_popularity_floor_and_sorts_by_dps()
    {
        var analysis = new MetaAnalyzer().Analyze(Snapshot());

        Assert.Equal(new[] { "Molten Strike of the Zenith", "Winter Orb" }, analysis.Skills.Select(s => s.Name));
    }

    [Fact]
    public void Groups_medium_combinations_and_ignores_notable_order()
    {
        var analysis = new MetaAnalyzer().Analyze(Snapshot());
        var profile = analysis.FindProfile("Molten Strike of the Zenith");

        Assert.NotNull(profile);
        Assert.Equal(3, profile!.TrackedBuilds);
        Assert.Equal(3, profile.SampledBuilds);
        Assert.Equal(2, profile.Medium.Count);
        // every sampled build wears a medium jewel, so the medium shares are of those three
        Assert.Equal(3, profile.BuildsWithJewels);
        Assert.Equal(3, profile.BuildsUsing(ClusterSize.Medium));
        Assert.Equal(0, profile.BuildsUsing(ClusterSize.Large));

        var top = profile.Medium[0];
        Assert.Equal("Cooked Alive + Sadist", top.Label);
        Assert.Equal(2, top.BuildCount);
        Assert.Equal(66.667d, top.PercentOfBuilds, 3);
        Assert.Equal("a", top.TopBuildName);
        Assert.Equal(350_000_000d, top.AverageDps, 3);

        Assert.Equal("Blazing Salvo + Sadist", profile.Medium[1].Label);
    }

    [Fact]
    public void Counts_a_duplicated_jewel_only_once_per_build()
    {
        var snapshot = Snapshot();
        snapshot.Characters[0].ClusterJewels.Add(Jewel(ClusterSize.Medium, "Sadist", "Cooked Alive"));

        var analysis = new MetaAnalyzer().Analyze(snapshot);
        var top = analysis.FindProfile("Molten Strike of the Zenith")!.Medium[0];

        Assert.Equal(2, top.BuildCount);
    }

    [Fact]
    public void Computes_global_leader_notables_and_size_mix()
    {
        var analysis = new MetaAnalyzer().Analyze(Snapshot());
        var global = analysis.Global;

        // four builds are in a tracked set (three Molten Strike, one Winter Orb); the fourth
        // Molten Strike character is not among the ladder rows that skill tracks, so it counts
        // towards nothing - the same rule that stopped "52 of 40"
        Assert.Equal(4, global.CharactersSampled);
        Assert.Equal(3, global.JewelsCatalogued);
        Assert.Equal(2, global.CombosFound);
        Assert.NotNull(global.LeaderCombo);
        Assert.Equal("Cooked Alive + Sadist", global.LeaderCombo!.Label);
        Assert.Equal(ClusterSize.Medium, global.LeaderCombo.Size);

        // two of the three characters wearing a medium jewel, not two of the four sampled: the Winter
        // Orb build has no cluster jewel at all, so it is not a build that could have run this
        Assert.Equal(66.667d, global.LeaderCombo.PercentOfBuilds, 3);
        Assert.Contains(global.LeaderCombo.Skills, s => s == "Molten Strike of the Zenith");

        Assert.NotEmpty(global.TopNotables);
        Assert.Contains(global.TopNotables, n => n.Name == "Sadist" && n.Count == 3);

        var medium = global.SizeMix.First(s => s.Size == ClusterSize.Medium);
        Assert.Equal(3, medium.Count);
        Assert.Equal(75d, medium.Percent, 3);

        Assert.Equal(4, global.TopDpsBuilds.Count);
        Assert.NotEmpty(analysis.Ladder);
        Assert.Equal("a", analysis.Ladder[0].Name);
    }

    [Fact]
    public void Each_profile_ranks_the_notables_its_own_builds_wear()
    {
        var analysis = new MetaAnalyzer().Analyze(Snapshot());

        // the panel is about one gem: the ranking under it is that gem's own notables, and the share
        // is over its own sample - Sadist is on all three Molten Strike builds
        var molten = analysis.FindProfile("Molten Strike of the Zenith")!;
        var sadist = molten.Notables.Single(n => n.Name == "Sadist");
        Assert.Equal(3, sadist.Count);
        Assert.Equal(100d, sadist.Percent, 3);

        // the fourth Molten Strike character is not among the ladder rows this skill tracks, so it is
        // not a sample of it and its Large jewel's notables are not in this ranking
        Assert.DoesNotContain(molten.Notables, n => n.Name == "Devastator");

        // the league list puts the three builds over the characters that wear a cluster jewel, so the
        // Winter Orb character - no jewel at all - no longer dilutes it
        var globalSadist = analysis.Global.TopNotables.Single(n => n.Name == "Sadist");
        Assert.Equal(100d, globalSadist.Percent, 3);

        // and a skill with no cluster jewel of its own ranks nothing rather than borrowing that list
        Assert.Empty(analysis.FindProfile("Winter Orb")!.Notables);
    }

    [Fact]
    public void Pending_builds_reflect_unsampled_ladder_rows()
    {
        var analysis = new MetaAnalyzer().Analyze(Snapshot());
        var profile = analysis.FindProfile("Molten Strike of the Zenith")!;

        // three ladder rows, all of them already sampled
        Assert.Equal(0, profile.PendingBuilds);
    }

    [Fact]
    public void A_skill_never_reports_more_samples_than_the_builds_it_tracks()
    {
        // the reported state: 52 sampled against 40 tracked, a rate above 100% that could not be
        // true of one set. The three extra characters were read in an earlier, deeper run and are
        // no longer among the skill's top builds, so they are not samples of it any more.
        var snapshot = Snapshot();
        var skill = snapshot.Skills[0];
        skill.TopBuilds = skill.TopBuilds.Take(2).ToList();

        snapshot.Characters.Add(Character("stale1", "Molten Strike of the Zenith", 1_000_000, ClusterSize.Medium, new[] { "Cooked Alive", "Sadist" }));
        snapshot.Characters.Add(Character("stale2", "Molten Strike of the Zenith", 900_000, ClusterSize.Medium, new[] { "Cooked Alive", "Sadist" }));

        var analysis = new MetaAnalyzer().Analyze(snapshot);
        var profile = analysis.FindProfile("Molten Strike of the Zenith")!;

        Assert.Equal(2, profile.TrackedBuilds);
        Assert.Equal(2, profile.SampledBuilds);
        Assert.Equal(0, profile.PendingBuilds);
        Assert.True(profile.SampledBuilds <= profile.TrackedBuilds);

        // and the leftover jewels do not quietly inflate the combination counts
        var combo = profile.Medium.Single(c => c.Notables.Contains("Cooked Alive"));
        Assert.Equal(2, combo.BuildCount);
    }

    [Fact]
    public void Global_totals_count_only_the_builds_inside_tracked_sets()
    {
        var snapshot = Snapshot();
        snapshot.Characters.Add(Character("stale", "Molten Strike of the Zenith", 1_000_000, ClusterSize.Medium, new[] { "Eye to Eye" }));

        var analysis = new MetaAnalyzer().Analyze(snapshot);
        var tracked = analysis.Profiles.Sum(p => p.SampledBuilds);

        Assert.Equal(tracked, analysis.Global.CharactersSampled);
        Assert.True(analysis.Global.CharactersSampled < snapshot.Characters.Count);
    }

    [Fact]
    public void Uses_the_builds_it_has_when_the_ladder_gave_no_ranking()
    {
        // no ranked rows: nothing to scope to, so the earlier sample still counts
        var snapshot = Snapshot();
        var skill = snapshot.Skills[0];
        skill.TopBuilds.Clear();

        var analysis = new MetaAnalyzer().Analyze(snapshot);
        var profile = analysis.FindProfile("Molten Strike of the Zenith")!;

        Assert.Equal(0, profile.TrackedBuilds);
        Assert.True(profile.SampledBuilds > 0);
        Assert.Equal(0, profile.PendingBuilds);
    }

    [Fact]
    public void Survives_a_snapshot_with_no_characters()
    {
        var snapshot = Snapshot();
        snapshot.Characters.Clear();

        var analysis = new MetaAnalyzer().Analyze(snapshot);

        Assert.Empty(analysis.Global.TopCombos);
        Assert.Null(analysis.Global.LeaderCombo);
        Assert.Equal(0, analysis.Global.CombosFound);
        Assert.NotEmpty(analysis.Ladder);
        Assert.All(analysis.Profiles, p => Assert.False(p.HasData));
    }

    [Fact]
    public void A_jewel_with_no_modifier_lines_is_worn_and_is_not_a_combination()
    {
        // eighty jewels read and every one of them carrying nothing put seventy-nine builds behind a
        // single "-" row: an empty jewel is an unread jewel, and it belongs in the denominator and
        // nowhere else
        var snapshot = Snapshot();
        var a = snapshot.Characters.First(character => character.Name == "a");
        a.WatcherEyesRead = true;
        a.EyeWalkVersion = CharacterPageScraper.EyeWalkVersion;
        a.WatcherEyes.Add(new WatcherEye());

        var eyes = new MetaAnalyzer().Analyze(snapshot).WatchersEyes;

        Assert.Equal(1, eyes.BuildsWithEye);
        Assert.Equal(1, eyes.EyesRead);
        Assert.Equal(1, eyes.EyesWithoutMods);
        Assert.Empty(eyes.Combos);
        Assert.Empty(eyes.Mods);
    }

    [Fact]
    public void A_build_sampled_under_two_gems_counts_for_both()
    {
        // a build in the top twenty of two gems is one character and two coverage rows; counting it
        // once made a twenty-build sample read as thirteen on the strip that says twenty was asked for
        var snapshot = Snapshot();
        var a = snapshot.Characters.First(character => character.Name == "a");
        a.WatcherEyesRead = true;
        a.SampledFor.Add("Molten Strike of the Zenith");
        a.SampledFor.Add("Winter Orb");

        var eyes = new MetaAnalyzer().Analyze(snapshot).WatchersEyes;

        Assert.Equal(1, eyes.Skills.Single(row => row.Skill == "Molten Strike of the Zenith").BuildsRead);
        Assert.Equal(1, eyes.Skills.Single(row => row.Skill == "Winter Orb").BuildsRead);
    }
}
