using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ForeverExiled.Core.Net;

/// <summary>
/// Turning what the browser hands back into the text it meant.
///
/// A page read that returns a string goes through at least one encoding on the way out of the WebView,
/// and on a real machine it went through two: the tooltip came back with its line breaks printed as
/// the two characters <c>\</c> and <c>n</c>, so a jewel's card was one enormous line, no line of it
/// named an aura, and every eye in the census was dropped as a block with "fewer than 2 modifiers".
/// The log said it plainly - <c>1 lines each</c> - and the parser was never at fault.
///
/// So the scripts return <c>b64:</c> and a base64 payload instead of raw text. Base64 is alphanumeric
/// plus two symbols, so no layer can escape anything inside it, and UTF-8 survives it whole - which
/// matters on pages where half the character names are Korean. Everything the reader gets back is
/// handed to <see cref="FromResult"/>: the prefix decides, and text without it goes down the old path
/// so a call that still returns a plain string keeps working.
/// </summary>
public static class JsText
{
    /// <summary>What the reader's scripts put in front of an encoded result.</summary>
    public const string Prefix = "b64:";

    /// <summary>
    /// The script fragment that encodes one string, for the scripts that return text. It travels as
    /// UTF-8 bytes rather than <c>btoa(text)</c>, which throws on anything outside Latin-1.
    /// </summary>
    public const string Encode =
        "const b64 = (s) => { const bytes = new TextEncoder().encode(s); let out = ''; " +
        "for (const byte of bytes) { out += String.fromCharCode(byte); } return '" + Prefix + "' + btoa(out); };";

    private static readonly JsonSerializerOptions UnwrapOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The text a script meant, from whatever shape its result came back in.</summary>
    public static string FromResult(string? result)
    {
        if (string.IsNullOrEmpty(result))
        {
            return string.Empty;
        }

        var text = Unwrap(result!);

        if (text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var payload = text[Prefix.Length..].Trim();

            // a page with nothing to say encodes to nothing, and that is an empty answer rather than an
            // error: the caller's "is there a tooltip at all" test is looking for exactly this
            if (payload.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            }
            catch (FormatException)
            {
                // not base64 after all: hand back what arrived rather than nothing
            }
        }

        return Unescape(text);
    }

    /// <summary>True when the text carries an encoded result rather than a plain string.</summary>
    public static bool LooksEncoded(string? text) =>
        text is not null && text.Contains(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The string inside one or two JSON string literals. The Windows handler returns its value as a
    /// JSON literal and a script that itself returns a JSON literal comes back quoted twice, which is
    /// the other half of how the line breaks turned into backslashes.
    /// </summary>
    private static string Unwrap(string result)
    {
        var text = result;

        for (var pass = 0; pass < 2 && text.Length >= 2 && text[0] == '"' && text[^1] == '"'; pass++)
        {
            try
            {
                var inner = JsonSerializer.Deserialize<string>(text, UnwrapOptions);
                if (inner is null)
                {
                    break;
                }

                text = inner;
            }
            catch (JsonException)
            {
                break;
            }
        }

        return text;
    }

    /// <summary>Escapes a JSON decoder leaves alone, for text that arrived as a bare string.</summary>
    private static string Unescape(string text)
    {
        if (!text.Contains('\\'))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character != '\\' || index + 1 >= text.Length)
            {
                builder.Append(character);
                continue;
            }

            switch (text[index + 1])
            {
                case 'n': builder.Append('\n'); index++; continue;
                case 'r': builder.Append('\r'); index++; continue;
                case 't': builder.Append('\t'); index++; continue;
                case '"': builder.Append('"'); index++; continue;
                case '\\': builder.Append('\\'); index++; continue;
            }

            if (text[index + 1] == 'u'
                && index + 5 < text.Length
                && int.TryParse(
                    text.AsSpan(index + 2, 4),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var code))
            {
                builder.Append((char)code);
                index += 5;
                continue;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
