using System.Globalization;
using System.Text.RegularExpressions;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// The two string helpers the jewel screens kept borrowing from the deleted tooltip parser: turning a
/// stored notable name into something readable, and turning a combination into a URL-safe slug.
///
/// They are here, and only they are here, because they are about text the app already holds. Nothing
/// in this file reads a page, a tooltip or a payload.
/// </summary>
public static partial class JewelText
{
    /// <summary>
    /// The readable half of a notable name. Older data stored the item text's link markup with it -
    /// <c>[affliction_notable_ancestral_echo]Ancestral Echo</c> - so a name is reduced to what the game
    /// actually prints, and an id-only name (<c>affliction_notable_eye_to_eye</c>) is title-cased.
    /// </summary>
    public static string ReadableName(string raw)
    {
        var name = (raw ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return name;
        }

        var tokens = BracketTokenRegex().Matches(name);
        if (tokens.Count > 0)
        {
            var onlyToken = tokens.Count == 1 && tokens[0].Index == 0 && tokens[0].Length == name.Length;
            name = onlyToken
                // [id|Name] / [Name] / [id|Name|...]: the last pipe-separated part is what the game prints
                ? ReadableToken(tokens[0].Groups["token"].Value)
                // [id]Name: the id is a link the text repeats, the name after it is the notable
                : BracketTokenRegex().Replace(name, match =>
                {
                    var parts = SplitToken(match.Groups["token"].Value);
                    return parts.Length > 1 ? parts[^1] : string.Empty;
                });
        }

        name = RunsOfWhitespaceRegex().Replace(name, " ").Trim();

        if (name.Contains('_') && !name.Contains(' '))
        {
            name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' '));
        }

        return name.Trim();
    }

    /// <summary>"Eye to Eye + Repeater" → "eye-to-eye-repeater", for a stable row id.</summary>
    public static string Slugify(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        var lastDash = false;
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                lastDash = false;
            }
            else if (!lastDash)
            {
                builder.Append('-');
                lastDash = true;
            }
        }

        return builder.ToString().Trim('-');
    }

    private static string ReadableToken(string token)
    {
        var parts = SplitToken(token);
        return parts.Length == 0 ? string.Empty : parts[^1];
    }

    private static string[] SplitToken(string token) =>
        token.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [GeneratedRegex(@"\[(?<token>[^\]]*)\]")]
    private static partial Regex BracketTokenRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex RunsOfWhitespaceRegex();
}
