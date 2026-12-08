using System.IO.Compression;
using System.Text;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Net;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// A character's Path of Building import code, read back into item texts.
///
/// The page a character is read from draws its items as tiles and keeps their modifiers in a hover card
/// no document carries - except here. The import code on that same page is the whole build in text:
/// every item, its name, its base and its modifier lines, which is the same shape the tooltip parsers
/// already read.
/// </summary>
public sealed class PoeBuildCodeTests
{
    private const string Build = """
        <?xml version="1.0" encoding="UTF-8"?>
        <PathOfBuilding>
          <Build level="100" className="Chieftain" mainSocketGroup="1" />
          <Items>
            <Item id="1">Rarity: UNIQUE
        Watcher's Eye
        Prismatic Jewel
        --------
        Item Level: 85
        --------
        +42% to Critical Strike Multiplier while affected by Hatred
        10% additional Physical Damage Reduction while affected by Determination
        </Item>
            <Item id="2">Rarity: RARE
        Gale Ward
        Vaal Regalia
        --------
        +102 to maximum Life
        </Item>
          </Items>
        </PathOfBuilding>
        """;

    /// <summary>The shape the site prints: base64 over a zlib stream over the build's XML.</summary>
    private static string Encode(string xml)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(xml);
            zlib.Write(bytes, 0, bytes.Length);
        }

        return Convert.ToBase64String(compressed.ToArray());
    }

    [Fact]
    public void A_code_is_told_apart_from_an_item_card()
    {
        var code = Encode(Build);

        Assert.True(PoeBuildCode.LooksLikeCode(code));
        Assert.False(PoeBuildCode.LooksLikeCode(Build));
        Assert.False(PoeBuildCode.LooksLikeCode("Watcher's Eye\nPrismatic Jewel"));
        Assert.False(PoeBuildCode.LooksLikeCode(string.Empty));
        Assert.False(PoeBuildCode.LooksLikeCode(null));
    }

    [Fact]
    public void The_build_comes_back_out_of_the_code()
    {
        var xml = PoeBuildCode.Decode(Encode(Build));

        Assert.NotNull(xml);
        Assert.Contains("<Item", xml!, StringComparison.Ordinal);

        var items = PoeBuildCode.ItemTexts(xml);

        Assert.Equal(2, items.Count);
        Assert.Contains("Watcher's Eye", items[0], StringComparison.Ordinal);
        Assert.Contains("Gale Ward", items[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_watchers_eye_in_the_code_parses_like_a_tooltip_would()
    {
        var xml = PoeBuildCode.Decode(Encode(Build))!;

        var texts = PoeBuildCode.WatcherEyeTexts(xml);

        Assert.Single(texts);

        var eye = WatcherEyeParser.Parse(texts[0]);

        Assert.NotNull(eye);
        Assert.Equal(85, eye!.ItemLevel);
        Assert.Equal(2, eye.Mods.Count);
        Assert.Equal(new[] { "Determination", "Hatred" }, eye.Auras);
        Assert.Equal(
            "+(#)% to Critical Strike Multiplier while affected by Hatred",
            eye.Mods[0].Pattern);
    }

    [Fact]
    public void Text_that_is_not_a_code_decodes_to_nothing_rather_than_throwing()
    {
        Assert.Null(PoeBuildCode.Decode("not a code at all, and not base64 either !!!"));
        Assert.Null(PoeBuildCode.Decode(string.Empty));
        Assert.Null(PoeBuildCode.Decode(null));
        Assert.Empty(PoeBuildCode.ItemTexts(null));
        Assert.Empty(PoeBuildCode.ItemTexts("no items here"));
    }
}
