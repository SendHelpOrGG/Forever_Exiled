using ForeverExiled.Core.Formatting;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// How a share of builds is printed. Three surfaces print one — the class chips, the notables
/// ranking, the unique combos — and the browser preview prints one too (<c>pctText</c> in
/// preview/atrium.js). They all go through <see cref="DpsFormatter.Share"/>, so this pins the rule
/// the preview uses: a whole number from ten up, one decimal below it.
/// </summary>
public class ShareFormatTests
{
    [Theory]
    [InlineData(34, "34%")]
    [InlineData(10, "10%")]
    [InlineData(100, "100%")]
    [InlineData(9.96, "10.0%")]
    [InlineData(8.41, "8.4%")]
    [InlineData(0.6, "0.6%")]
    [InlineData(0, "0.0%")]
    public void A_share_rounds_the_way_the_preview_rounds_it(double percent, string expected)
    {
        Assert.Equal(expected, DpsFormatter.Share(percent));
    }

    [Fact]
    public void A_share_that_is_not_a_number_says_so_instead_of_printing_NaN()
    {
        Assert.Equal("–", DpsFormatter.Share(double.NaN));
        Assert.Equal("–", DpsFormatter.Share(double.PositiveInfinity));
    }

    /// <summary>
    /// The column it goes in is 36px wide (designs.css <c>.a-notrow</c>), so the widest thing it can
    /// ever hold has to stay inside that. A hundred percent is the worst case.
    /// </summary>
    [Fact]
    public void The_widest_share_the_column_can_hold_is_still_short()
    {
        Assert.True(DpsFormatter.Share(100).Length <= 5);
        Assert.True(DpsFormatter.Share(99.9).Length <= 5);
    }
}
