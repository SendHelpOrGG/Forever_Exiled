using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// Reading a Watcher's Eye out of a hover tooltip.
///
/// The jewel has no payload to parse: everything it says is a line of text in a tooltip that only
/// exists while the pointer rests on it, so these are the exact shapes the reader hands over - the
/// separators, the item level, the aura clauses, a tooltip that wrapped a long modifier over two
/// lines, and the resource modifiers the tab counts but does not rank.
/// </summary>
public sealed class WatcherEyeParserTests
{
    private const string Tooltip = """
        Watcher's Eye
        Prismatic Jewel
        --------
        Item Level: 85
        --------
        +42% to Critical Strike Multiplier while affected by Hatred
        10% additional Physical Damage Reduction while affected by Determination
        6% chance to Evade Attack Hits while affected by Grace
        --------
        Corrupted
        """;

    [Fact]
    public void Reads_a_jewel_out_of_a_tooltip()
    {
        var eye = WatcherEyeParser.Parse(Tooltip);

        Assert.NotNull(eye);
        Assert.Equal(85, eye!.ItemLevel!.Value);
        Assert.True(eye.Corrupted);
        Assert.Equal(3, eye.Mods.Count);
        Assert.Equal(new[] { "Determination", "Grace", "Hatred" }, eye.Auras);
        Assert.All(eye.Mods, mod => Assert.False(mod.IsResource));
        Assert.Equal(3, eye.RankedCount);
    }

    [Fact]
    public void A_roll_is_part_of_the_value_and_not_of_the_modifier()
    {
        var fortyTwo = WatcherEyeParser.Parse(Tooltip)!;
        var thirtyEight = WatcherEyeParser.Parse(Tooltip.Replace("+42%", "+38%"))!;

        Assert.Equal(fortyTwo.RankedPatterns, thirtyEight.RankedPatterns);
        Assert.Equal(fortyTwo.ComboKey, thirtyEight.ComboKey);
        Assert.NotEqual(fortyTwo.Mods[0].Text, thirtyEight.Mods[0].Text);
    }

    [Fact]
    public void The_three_implicits_are_flagged_and_the_rolls_are_ranked()
    {
        // the jewel from ArthurTroll_Explody, line for line: three implicits a Watcher's Eye always
        // carries (4 to 6%), then the two or three modifiers it actually rolled
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Limited to: 1
            Intangibility: 27%
            Item Level: 86
            --------
            6% increased maximum Energy Shield
            5% increased maximum Life
            6% increased maximum Mana
            +22% to Damage over Time Multiplier while affected by Malevolence
            12% increased Recovery rate of Life and Energy Shield while affected by Malevolence
            Regenerate 1.15% of Life per second while affected by Vitality
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        // six lines read, three of them implicits; the roll is three modifiers and every one is ranked
        Assert.Equal(6, eye.Mods.Count);
        Assert.Equal(3, eye.ResourceCount);
        Assert.Equal(3, eye.RankedCount);
        Assert.Equal(new[] { "Malevolence", "Malevolence", "Vitality" }, eye.Mods.Where(m => !m.IsResource).Select(m => m.Aura));
        var rolled = new[]
        {
            "+(#)% to Damage over Time Multiplier while affected by Malevolence",
            "Regenerate #% of Life per second while affected by Vitality",
            "#% increased Recovery rate of Life and Energy Shield while affected by Malevolence",
        };

        Assert.Equal(
            rolled.OrderBy(p => p, StringComparer.Ordinal),
            eye.RankedPatterns.OrderBy(p => p, StringComparer.Ordinal));
        Assert.All(eye.Mods.Where(m => m.IsResource), mod => Assert.Equal(0, mod.Aura.Length));
        Assert.False(eye.IsResourceOnly);
    }

    [Fact]
    public void A_rolled_modifier_that_mentions_life_or_mana_is_still_ranked()
    {
        // "increased maximum life/mana/energy shield" is the implicit set; these three are rolls, and a
        // phrase list that flagged any mention of life or mana took them out of the ranking with it
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 84
            --------
            20% increased Life Recovery Rate while affected by Vitality
            Gain 10% of Maximum Mana as Extra Maximum Energy Shield while affected by Clarity
            +45% to Critical Strike Multiplier while affected by Hatred
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        Assert.Equal(3, eye.Mods.Count);
        Assert.Equal(0, eye.ResourceCount);
        Assert.Equal(3, eye.RankedCount);
    }

    [Fact]
    public void The_implicits_are_three_modifiers_and_not_one_welded_line()
    {
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 86
            --------
            6% increased maximum Energy Shield
            5% increased maximum Life
            6% increased maximum Mana
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        // three lines, three modifiers, each exactly its own sentence - no welded "#% increased maximum
        // Energy Shield 5% increased maximum Life 6% increased maximum Mana"
        Assert.Equal(3, eye.Mods.Count);
        Assert.Equal("6% increased maximum Energy Shield", eye.Mods[0].Text);
        Assert.Equal("5% increased maximum Life", eye.Mods[1].Text);
        Assert.Equal("6% increased maximum Mana", eye.Mods[2].Text);
        Assert.All(eye.Mods, mod => Assert.True(mod.IsResource));

        // and with nothing rolled there is nothing to rank, which is how the callers read a failed read
        Assert.Equal(0, eye.RankedCount);
        Assert.True(eye.IsResourceOnly);
    }

    [Fact]
    public void A_modifier_wrapped_over_two_lines_is_one_modifier()
    {
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 86
            --------
            Gain 12% of Maximum Mana as Extra
            Maximum Energy Shield while affected by Clarity
            +40% to Critical Strike Multiplier while affected by Hatred
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        Assert.Equal(2, eye.Mods.Count);
        Assert.Equal("Clarity", eye.Mods[0].Aura);
        Assert.Contains("Maximum Energy Shield while affected by Clarity", eye.Mods[0].Text);
        Assert.False(eye.Mods[0].IsResource);
    }

    [Fact]
    public void A_rare_prismatic_jewel_is_not_a_watchers_eye()
    {
        var tooltip = """
            Doom Spark
            Prismatic Jewel
            --------
            Item Level: 84
            --------
            +8% to all Elemental Resistances
            14% increased Cold Damage
            """;

        Assert.Null(WatcherEyeParser.Parse(tooltip));
        Assert.False(WatcherEyeParser.IsWatcherEyeText(tooltip));
    }

    [Fact]
    public void A_jewel_whose_every_line_is_a_resource_modifier_still_groups()
    {
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            30% increased Life Recovery Rate while affected by Vitality
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        Assert.True(eye.IsResourceOnly);
        Assert.Empty(eye.RankedPatterns);
        Assert.Equal("(resource modifiers only)", eye.ComboKey);
    }

    [Fact]
    public void Item_text_markup_does_not_survive_a_modifier()
    {
        var tooltip = """
            Watcher's Eye
            Prismatic Jewel
            --------
            +35% to Critical Strike Multiplier while affected by [Hatred|Hatred]
            """;

        var eye = WatcherEyeParser.Parse(tooltip)!;

        Assert.Single(eye.Mods);
        Assert.Equal("Hatred", eye.Mods[0].Aura);
        Assert.DoesNotContain("[", eye.Mods[0].Text);
    }

    [Fact]
    public void The_reader_harvests_both_jewels_out_of_the_same_block_list()
    {
        var page = """
            <html><body><div id="forever-exiled-items">
            <pre class="fe-item">Dragon Ruin
            Large Cluster Jewel
            Adds 12 Passive Skills
            1 Added Passive Skill is Eye to Eye</pre>
            <pre class="fe-item">Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 85
            --------
            +44% to Critical Strike Multiplier while affected by Hatred
            1 Added Passive Skill is Repeater</pre>
            </div></body></html>
            """;

        var eyes = CharacterPageScraper.ParseWatcherEyes(page);

        Assert.Single(eyes);
        Assert.Equal("+(#)% to Critical Strike Multiplier while affected by Hatred", eyes[0].RankedPatterns[0]);
        Assert.True(CharacterPageScraper.HasItemBlocks(page));
        Assert.False(CharacterPageScraper.HasItemBlocks("<html><body>nothing</body></html>"));
    }

    [Fact]
    public void A_page_whose_tiles_were_never_hovered_is_not_a_page_that_was_read()
    {
        // the walk writes how many tiles it found into the document, and zero is the answer for a page
        // nobody looked at - the difference between "this build wears no eye" and "this page was never
        // read" is the whole reason a hundred-page census came back empty
        Assert.Equal(0, CharacterPageScraper.ItemTilesLooked("<html><body><div id=\"forever-exiled-items\"></div></body></html>"));
        Assert.Equal(0, CharacterPageScraper.ItemTilesLooked(string.Empty));
        Assert.Equal(0, CharacterPageScraper.ItemTilesLooked("<html><body><p>no host here</p></body></html>"));

        const string Harvested = """
            <html><body><div id="forever-exiled-items" data-tiles="31">
            <pre class="fe-item">Watcher's Eye
            Prismatic Jewel
            --------
            +40% to Critical Strike Multiplier while affected by Hatred</pre>
            </div></body></html>
            """;

        Assert.Equal(31, CharacterPageScraper.ItemTilesLooked(Harvested));
        Assert.Single(CharacterPageScraper.ParseWatcherEyes(Harvested));
    }

    [Fact]
    public void The_walk_knows_a_jewel_by_what_its_tooltip_says()
    {
        Assert.True(CharacterPageScraper.LooksLikeJewel("Watcher's Eye\nPrismatic Jewel\n--------"));
        Assert.True(CharacterPageScraper.LooksLikeJewel("Dragon Ruin\nLarge Cluster Jewel\nAdds 12 Passive Skills"));
        Assert.False(CharacterPageScraper.LooksLikeJewel("Rarity: Rare\nGale Ward\nVaal Regalia"));
        Assert.False(CharacterPageScraper.LooksLikeJewel(string.Empty));
        Assert.False(CharacterPageScraper.LooksLikeJewel(null));
    }

    [Fact]
    public void A_jewel_buried_in_a_whole_equipment_panel_is_still_read()
    {
        // a character page hands over every item it draws, not only the jewels: the eye sits behind
        // twenty blocks of boots, gloves and flasks, and the parser has to walk past all of them
        var blocks = new List<string>();
        for (var index = 0; index < 20; index++)
        {
            blocks.Add($"<pre class=\"fe-item\">Rarity: Rare\nItem {index}\nVaal Regalia\n+{100 + index} to maximum Life</pre>");
        }

        blocks.Add("""
            <pre class="fe-item">Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 86
            --------
            +48% to Critical Strike Multiplier while affected by Hatred
            8% chance to Evade Attack Hits while affected by Grace</pre>
            """);

        var page = "<html><body><div id=\"forever-exiled-items\" data-tiles=\"21\">"
            + string.Concat(blocks)
            + "</div></body></html>";

        var eyes = CharacterPageScraper.ParseWatcherEyes(page);

        Assert.Single(eyes);
        Assert.Equal(
            "+(#)% to Critical Strike Multiplier while affected by Hatred",
            eyes[0].RankedPatterns[0]);
        Assert.Equal(21, CharacterPageScraper.ItemTilesLooked(page));
    }

    [Fact]
    public void A_second_items_affixes_in_the_same_block_are_not_this_jewels_modifiers()
    {
        // the page can leave two tooltips on screen, and a harvest that reads them as one block hands
        // over the eye and a rare Prismatic Jewel in the same text. The eye's own rule is the filter:
        // every modifier it rolls is conditional on an aura, and none of the rare jewel's affixes are -
        // welding them on is how one row came to read "#% increased Area of Effect +%# Chance to Block
        // Spell Damage while wielding a Staff %% increased Global Physical Damage ..." to the end of it
        const string Glued = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 85
            --------
            +40% to Critical Strike Multiplier while affected by Hatred
            --------
            Corrupted
            Rarity: Rare
            Doom Whorl
            Prismatic Jewel
            --------
            Item Level: 84
            --------
            12% increased Area of Effect
            +8% Chance to Block Spell Damage while wielding a Staff
            %% increased Global Physical Damage
            %% increased Spell Critical Strike Chance
            +14% to Global Critical Strike Multiplier
            +21% chance to Avoid being Shocked
            %% increased Damage if you've Killed Recently
            %% increased Attack Speed with One Handed Melee Weapons
            """;

        var eye = WatcherEyeParser.Parse(Glued);

        Assert.NotNull(eye);
        Assert.Single(eye!.Mods);
        Assert.Equal("+(#)% to Critical Strike Multiplier while affected by Hatred", eye.Mods[0].Pattern);
        Assert.Equal("Hatred", eye.Mods[0].Aura);
    }

    [Fact]
    public void A_line_that_never_names_an_aura_is_not_a_modifier()
    {
        // a truncated first line and a rare jewel's affixes behind it: nothing in here names an aura,
        // so nothing in here is this jewel's, and the eye keeps one modifier - the one that does
        const string Ragged = """
            Watcher's Eye
            Prismatic Jewel
            --------
            12% increased Global Physical Damage
            8% Chance to Block Spell Damage while wielding a Staff
            14% increased Spell Critical Strike Chance
            21% chance to Avoid being Shocked
            +40% to Critical Strike Multiplier while affected by Hatred
            """;

        var eye = WatcherEyeParser.Parse(Ragged);

        Assert.NotNull(eye);
        Assert.Single(eye!.Mods);
        Assert.Contains("Hatred", eye.Mods[0].Pattern, StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_with_only_the_header_is_below_the_floor_a_jewel_can_roll()
    {
        // the jewel always rolls two or three modifiers, so a block that yields none is a tooltip the
        // read missed. The parser reports what the block says; the reader is what decides that a block
        // under this floor is not a jewel and leaves the page to be opened again
        const string Header = """
            Watcher's Eye
            Prismatic Jewel
            --------
            Item Level: 86
            --------
            Corrupted
            """;

        var eye = WatcherEyeParser.Parse(Header);

        Assert.NotNull(eye);
        Assert.Empty(eye!.Mods);
        Assert.True(eye.Mods.Count < WatcherEye.MinimumMods);
        Assert.Equal(2, WatcherEye.MinimumMods);
    }
}
