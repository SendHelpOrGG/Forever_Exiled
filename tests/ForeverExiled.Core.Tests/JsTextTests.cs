using System.Text;
using ForeverExiled.Core.Net;
using Xunit;

namespace ForeverExiled.Core.Tests;

/// <summary>
/// What a browser hands back, turned into the text it meant.
///
/// Every one of these shapes arrived on a real machine: the plain string, the JSON literal the WebView
/// wraps it in, the same literal quoted twice, and the escaped newlines that made a jewel's whole card
/// one line - which the parser then dropped as a block with fewer than two modifiers, eighty pages
/// running, while the page had answered perfectly well.
/// </summary>
public sealed class JsTextTests
{
    [Fact]
    public void A_plain_result_is_the_text() =>
        Assert.Equal("Watcher's Eye", JsText.FromResult("Watcher's Eye"));

    [Fact]
    public void A_json_literal_keeps_its_newlines()
    {
        var result = "\"Watcher's Eye\\nPrismatic Jewel\\n--------\\n6% increased maximum Life\"";

        Assert.Equal(
            "Watcher's Eye\nPrismatic Jewel\n--------\n6% increased maximum Life",
            JsText.FromResult(result));
    }

    [Fact]
    public void A_literal_quoted_twice_is_unwrapped_twice()
    {
        // the WebView encodes its value and the script's own JSON return encodes it again: one decode
        // leaves the backslashes in place, which is what the census was reading
        var result = "\"\\\"Watcher's Eye\\\\nPrismatic Jewel\\\"\"";

        Assert.Equal("Watcher's Eye\nPrismatic Jewel", JsText.FromResult(result));
    }

    [Fact]
    public void Escaped_text_without_a_literal_is_decoded()
    {
        // no surrounding quotes at all, and the line breaks still printed as backslash-n
        Assert.Equal("a\nb\tc", JsText.FromResult("a\\nb\\tc"));
    }

    [Fact]
    public void An_encoded_result_is_base64_and_survives_any_layer()
    {
        var text = "Watcher's Eye\n+22% to Damage over Time Multiplier while affected by Malevolence";
        var encoded = JsText.Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

        Assert.Equal(text, JsText.FromResult(encoded));
        Assert.Equal(text, JsText.FromResult("\"" + encoded + "\""));
        Assert.True(JsText.LooksEncoded(encoded));
    }

    [Fact]
    public void An_encoded_result_keeps_characters_outside_latin_one()
    {
        // half the ladder's character names are Korean, and btoa throws on them without the UTF-8 pass
        var text = "마을사람인판이가판함정에용사떨어진결과";

        Assert.Equal(text, JsText.FromResult(JsText.Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void An_empty_page_is_an_empty_answer()
    {
        Assert.Equal(string.Empty, JsText.FromResult(null));
        Assert.Equal(string.Empty, JsText.FromResult(string.Empty));
        Assert.Equal(string.Empty, JsText.FromResult("\"\""));
        Assert.Equal(string.Empty, JsText.FromResult(JsText.Prefix));
    }

    [Fact]
    public void The_alt_and_the_card_id_come_back_apart()
    {
        // the tile answers "Watcher's Eye Prismatic Jewel\u0001_r_1n_": the id is how the read asks for
        // that tile's card by name instead of taking whatever box is on screen
        var hovered = JsText.FromResult(
            JsText.Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes("Watcher's Eye Prismatic Jewel\u0001_r_1n_")));

        var split = hovered.IndexOf('\u0001');

        Assert.True(split > 0);
        Assert.Equal("Watcher's Eye Prismatic Jewel", hovered[..split]);
        Assert.Equal("_r_1n_", hovered[(split + 1)..]);
    }

    [Fact]
    public void The_encode_fragment_returns_the_prefix_the_reader_expects()
    {
        Assert.Contains("btoa", JsText.Encode, StringComparison.Ordinal);
        Assert.Contains("TextEncoder", JsText.Encode, StringComparison.Ordinal);
        Assert.Contains(JsText.Prefix, JsText.Encode, StringComparison.Ordinal);
    }
}
