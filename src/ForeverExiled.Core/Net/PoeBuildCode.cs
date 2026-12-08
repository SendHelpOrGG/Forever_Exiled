using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ForeverExiled.Core.Net;

/// <summary>
/// A character's "Import Code for Path of Building", read back into the item texts inside it.
///
/// poe.ninja prints that code on every character page, and it is the one place on the page where an
/// item's modifiers exist as text: the page itself draws items as tiles and keeps the modifiers in a
/// hover card no document carries, which is why this app has been chasing tooltips. The code is the
/// whole build - every equipped item, its rarity, its name, its base and its modifier lines, in the
/// same shape the game's own clipboard uses.
///
/// The format is base64 over a zlib stream over XML (sometimes URL-encoded first). A code that does
/// not decode is not an error to shout about: the reader falls back to the tooltips it already reads,
/// and this is only ever a better source when it is there.
/// </summary>
public static partial class PoeBuildCode
{
    /// <summary>
    /// True when the text looks like an import code rather than an item card: one long line of base64
    /// and no room for a tooltip's words.
    /// </summary>
    public static bool LooksLikeCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length < 120 || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        return trimmed.All(character =>
            char.IsLetterOrDigit(character) || character is '+' or '/' or '=' or '-' or '_');
    }

    /// <summary>
    /// The XML inside a code, or null when it is not one. Both compressed shapes are tried because the
    /// site has used zlib and the game's own encoder has used raw deflate.
    /// </summary>
    public static string? Decode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var trimmed = code.Trim().Replace('-', '+').Replace('_', '/');

        // padding is not always kept in the string a page shows
        var padding = trimmed.Length % 4;
        if (padding != 0)
        {
            trimmed += new string('=', 4 - padding);
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(trimmed);
        }
        catch (FormatException)
        {
            return null;
        }

        foreach (var xml in new[] { Inflate(raw, zlib: true), Inflate(raw, zlib: false) })
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                continue;
            }

            // some encoders URL-encode the XML before compressing it
            var text = xml!.TrimStart();
            if (text.StartsWith("%3C", StringComparison.OrdinalIgnoreCase))
            {
                text = Uri.UnescapeDataString(text);
            }

            if (text.Contains("<Item", StringComparison.OrdinalIgnoreCase))
            {
                return text;
            }
        }

        return null;
    }

    /// <summary>
    /// Every item block in a decoded build, in the order the build lists them: each one is the text a
    /// hover card would have shown - rarity, name, base, modifiers - so the parsers that read tooltips
    /// read these unchanged.
    /// </summary>
    public static List<string> ItemTexts(string? xml)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(xml))
        {
            return items;
        }

        try
        {
            var document = XDocument.Parse(xml);
            foreach (var item in document.Descendants().Where(element => element.Name.LocalName == "Item"))
            {
                var text = item.Value.Trim();
                if (text.Length > 0)
                {
                    items.Add(text);
                }
            }

            if (items.Count > 0)
            {
                return items;
            }
        }
        catch (System.Xml.XmlException)
        {
            // not well-formed: the regex below reads what is there rather than nothing
        }

        foreach (Match match in ItemBlock().Matches(xml))
        {
            var text = System.Net.WebUtility.HtmlDecode(match.Groups["text"].Value).Trim();
            if (text.Length > 0)
            {
                items.Add(text);
            }
        }

        return items;
    }

    /// <summary>An item's text back out of a code, when the caller only wants one kind of item.</summary>
    public static List<string> WatcherEyeTexts(string? xml) =>
        ItemTexts(xml)
            .Where(text => text.Contains("Watcher's Eye", StringComparison.OrdinalIgnoreCase))
            .ToList();

    private static string? Inflate(byte[] raw, bool zlib)
    {
        try
        {
            using var input = new MemoryStream(raw);
            using Stream decompressor = zlib
                ? new ZLibStream(input, CompressionMode.Decompress)
                : new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            decompressor.CopyTo(output);
            return Encoding.UTF8.GetString(output.ToArray());
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"<Item[^>]*>(?<text>.*?)</Item>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ItemBlock();
}
