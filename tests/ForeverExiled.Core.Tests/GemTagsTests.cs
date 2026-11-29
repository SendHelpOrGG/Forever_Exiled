using ForeverExiled.Core.Analysis;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// The gem tags are data, so these check the data and the two rules the app leans on: a gem that is
/// in the table gets the game's own order, and a gem that is not gets nothing rather than a guess.
/// </summary>
public sealed class GemTagsTests
{
    [Fact]
    public void WinterOrbCarriesTheGamesOwnTagLine()
    {
        var tags = GemTags.For("Winter Orb");

        Assert.Equal(
            new[] { "Cold", "Spell", "Channelling", "AoE", "Duration", "Projectile", "Orb" },
            tags);
    }

    [Fact]
    public void TransfiguredGemsAreTheirOwnEntry()
    {
        var tags = GemTags.For("Static Strike of Gathering Lightning");

        Assert.Contains("Lightning", tags);
        Assert.Contains("Chaining", tags);
        Assert.DoesNotContain("Cold", tags);
    }

    [Fact]
    public void LookupIgnoresCase()
    {
        Assert.Equal(GemTags.For("Winter Orb"), GemTags.For("winter orb"));
    }

    [Fact]
    public void AnUnknownGemHasNoTags()
    {
        Assert.Empty(GemTags.For("A Skill That Does Not Exist"));
        Assert.Empty(GemTags.For(string.Empty));
        Assert.Empty(GemTags.For(null));
        Assert.Equal(string.Empty, GemTags.Line("A Skill That Does Not Exist"));
    }

    [Fact]
    public void AVariantNewerThanTheTableInheritsItsBaseGem()
    {
        // the fallback exists for a gem released after this table was generated; it must answer with
        // the family's tags, not with nothing
        var tags = GemTags.For("Winter Orb of Some Future League");

        Assert.Equal(GemTags.For("Winter Orb"), tags);
    }

    [Fact]
    public void TheTableIsTheBundledResource()
    {
        // a missing or malformed embedded resource would leave every gem untagged and say nothing
        Assert.True(GemTags.Count > 400, $"only {GemTags.Count} gems were loaded");
    }

    [Fact]
    public void LineUsesTheStudiesSeparator()
    {
        Assert.Equal("Cold · Spell · Channelling · AoE · Duration · Projectile · Orb",
            GemTags.Line("Winter Orb"));
    }
}
