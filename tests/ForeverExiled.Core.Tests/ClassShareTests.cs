using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// The numbers under the skill title. The chips say "66% of this skill's builds", so the share has
/// to be a share of the builds we hold for that skill — not of the league-wide figure the overview
/// publishes, which is what made a class the site shows at 34% read 5% in the app.
/// </summary>
public class ClassShareTests
{
    private static BuildRef Build(string className) => new()
    {
        Name = "exile_" + Guid.NewGuid().ToString("N")[..6],
        Account = "acc",
        ClassName = className,
        MainSkill = "Molten Strike of the Zenith",
        Level = 97,
        Dps = 1_000_000,
    };

    [Fact]
    public void Shares_add_up_to_one_hundred_even_when_the_skill_is_huge()
    {
        var rows = new List<BuildRef>();
        for (var index = 0; index < 66; index++)
        {
            rows.Add(Build("Juggernaut"));
        }

        for (var index = 0; index < 34; index++)
        {
            rows.Add(Build("Slayer"));
        }

        var shares = ClassShares.From(rows);

        Assert.Equal(2, shares.Count);
        Assert.Equal("Juggernaut", shares[0].Name);
        Assert.Equal(66, Math.Round(shares[0].Percent));
        Assert.Equal("Slayer", shares[1].Name);
        Assert.Equal(34, Math.Round(shares[1].Percent));
        Assert.Equal(100, Math.Round(shares.Sum(share => share.Percent)), 0);
    }

    [Fact]
    public void Shares_ignore_rows_without_a_class()
    {
        var rows = new List<BuildRef> { Build("Slayer"), Build("Slayer"), Build("Juggernaut"), Build(string.Empty) };

        var shares = ClassShares.From(rows);

        Assert.Equal(2, shares.Count);
        Assert.Equal(50, Math.Round(shares[0].Percent));
        Assert.Equal(100, Math.Round(shares.Sum(share => share.Percent)), 0);
    }

    [Fact]
    public void No_classed_rows_is_an_empty_list_rather_than_a_division_by_zero()
    {
        Assert.Empty(ClassShares.From(new List<BuildRef> { Build(string.Empty) }));
    }

    [Fact]
    public void Repair_recovers_shares_measured_against_the_league_wide_count()
    {
        // what an older build wrote: 66 of 2000 rows over a class-held population of 100
        var skill = new SkillStat
        {
            Name = "Molten Strike of the Zenith",
            BuildCount = 2000,
            Classes = new List<ClassShare>
            {
                new() { Name = "Slayer", Count = 34, Percent = 1.7 },
                new() { Name = "Juggernaut", Count = 66, Percent = 3.3 },
            },
        };

        ClassShares.Repair(skill);

        Assert.Equal("Juggernaut", skill.Classes[0].Name);
        Assert.Equal(66, Math.Round(skill.Classes[0].Percent));
        Assert.Equal(34, Math.Round(skill.Classes[1].Percent));
        Assert.Equal(100, Math.Round(skill.Classes.Sum(share => share.Percent)), 0);
        Assert.Equal(66, Math.Round(skill.TopClassPercent));
    }

    [Fact]
    public void Repair_leaves_a_correct_document_where_it_is()
    {
        var skill = new SkillStat
        {
            Name = "Winter Orb",
            Classes = new List<ClassShare>
            {
                new() { Name = "Occultist", Count = 3, Percent = 75 },
                new() { Name = "Hierophant", Count = 1, Percent = 25 },
            },
        };

        ClassShares.Repair(new SnapshotDocument { Skills = new List<SkillStat> { skill } });

        Assert.Equal(75, Math.Round(skill.Classes[0].Percent));
        Assert.Equal(25, Math.Round(skill.Classes[1].Percent));
    }
}
