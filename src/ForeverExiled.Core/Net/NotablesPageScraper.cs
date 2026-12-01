using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Net;

/// <summary>
/// Reads a skill's notable ranking out of the site's own HTML.
/// </summary>
/// <remarks>
/// The search API refuses a version as soon as poe.ninja re-snapshots, which is daily, and the reader
/// sees the table anyway: they pick a cluster size in the site's dropdown and it is there. So the page
/// is the source and the API is the fallback, not the other way round — the page carries no version to
/// go stale.
///
/// Parsing assumes no table shape. It walks the page's words and, wherever a run of them spells a name
/// the notable table knows, the first figure after that run is that notable's. The site has changed its
/// markup twice and both shapes keep their names; a closed list of names is the one thing they share.
/// </remarks>
public static class NotablesPageScraper
{
    /// <summary>What a page yielded: the rows, the bench they are of, and how the read went.</summary>
    public sealed record PageRead(
        IReadOnlyList<LadderNotable> Rows,
        int Bench,
        IReadOnlyList<string> ClusterLinks,
        string Report);

    /// <summary>Nothing read — a page that would not load, or one with no words.</summary>
    public static readonly PageRead Empty = new(
        Array.Empty<LadderNotable>(),
        0,
        Array.Empty<string>(),
        "page: not read");

    private static readonly Regex WordPattern =
        new("[A-Za-z][A-Za-z'\u2019-]*", RegexOptions.Compiled);

    private static readonly Regex PercentPattern =
        new(@"([0-9]{1,3}(?:\.[0-9]{1,2})?)\s*%", RegexOptions.Compiled);

    private static readonly Regex CountPattern =
        new(@"\b([0-9][0-9,]{0,6})\b", RegexOptions.Compiled);

    private static readonly Regex BenchPattern =
        new(@"([0-9][0-9,]{2,7})\s*builds", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The page's own links that mention a cluster or a jewel: that is how the site spells "show me the
    /// cluster table", discovered from the page instead of guessed here.
    /// </summary>
    private static readonly Regex LinkPattern =
        new(@"(?:href|data-href|data-url|value)=""([^""]*(?:cluster|jewel)[^""]*)""",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The builds this page links to. A ladder row is a link to the character behind it, and those
    /// pages are where a build's jewels are actually written down: the ladder itself carries the
    /// keystones and the numbers, never the cluster notables.
    /// </summary>
    private static readonly Regex CharacterPattern =
        new("href=\"(/?poe1/builds/[^\"]*/character/[^\"#?]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <param name="isKnown">Whether a run of words is a cluster notable — the app's own table.</param>
    /// <param name="canonical">The table's spelling of a name, so the rows key the size table later.</param>
    /// <param name="bench">What to divide by when the page prints percentages and not counts.</param>
    public static PageRead Read(
        string html,
        Func<string, bool>? isKnown,
        Func<string, string?>? canonical,
        int bench)
    {
        if (string.IsNullOrWhiteSpace(html) || isKnown is null)
        {
            return Empty;
        }

        var text = PlainText(html);
        var words = WordPattern.Matches(text);

        // the page prints its own denominator ("1,437 builds"); it beats the snapshot's count, because
        // the percentages beneath it are of that number and of nothing else
        var pageBench = 0;
        var benchMatch = BenchPattern.Match(text);
        if (benchMatch.Success
            && int.TryParse(Replace(benchMatch.Groups[1].Value), out var parsedBench)
            && parsedBench > 1)
        {
            pageBench = parsedBench;
        }

        var effective = pageBench > 0 ? pageBench : bench;

        // Pass one collects the names; pass two gives each one the text between it and the next name.
        // A window of fixed length would reach into the following row on a row that prints no figure,
        // and credit one notable with another's percentage.
        var hits = new List<(string Name, int Start, int End)>();
        for (var index = 0; index < words.Count; index++)
        {
            for (var length = Math.Min(5, words.Count - index); length >= 1; length--)
            {
                var candidate = Join(words, index, length);
                if (!isKnown(candidate))
                {
                    continue;
                }

                // longest run first: "Storm Drinker" is a notable, "Storm" on its own is not
                hits.Add((candidate, words[index].Index, words[index + length - 1].Index + words[index + length - 1].Length));
                index += length - 1;
                break;
            }
        }

        var best = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var asPercent = 0;
        var asCount = 0;

        for (var hit = 0; hit < hits.Count; hit++)
        {
            var ceiling = hit + 1 < hits.Count ? hits[hit + 1].Start : text.Length;
            var window = text[hits[hit].End..Math.Min(ceiling, Math.Min(text.Length, hits[hit].End + 240))];
            var count = 0;

            var percentMatch = PercentPattern.Match(window);
            if (window.Length > 0
                && percentMatch.Success
                && effective > 0
                && double.TryParse(
                    percentMatch.Groups[1].Value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var percent))
            {
                count = (int)Math.Round(percent / 100.0 * effective);
                if (count > 0)
                {
                    asPercent++;
                }
            }

            if (count == 0 && window.Length > 0)
            {
                var countMatch = CountPattern.Match(window);
                if (countMatch.Success
                    && int.TryParse(Replace(countMatch.Groups[1].Value), out var raw)
                    && raw > 0)
                {
                    count = raw;
                    asCount++;
                }
            }

            // a figure equal to the bench is the page's own denominator ("1,923 builds") being read
            // back as a notable's count, or a 100% that no ranking prints - either way it is the
            // number this pass exists to avoid inventing, so it is dropped rather than shown
            if (count == 0 || (effective > 0 && count >= effective))
            {
                continue;
            }

            var label = canonical?.Invoke(hits[hit].Name) ?? hits[hit].Name;
            if (best.TryGetValue(label, out var known) && known >= count)
            {
                continue;
            }

            best[label] = count;
        }

        var rows = best
            .Select(pair => new LadderNotable { Name = pair.Key, Count = pair.Value })
            .OrderByDescending(row => row.Count)
            .Take(60)
            .ToList();

        var links = new List<string>();
        foreach (Match link in LinkPattern.Matches(html))
        {
            var value = WebUtility.HtmlDecode(link.Groups[1].Value);
            if (value.Length > 0 && !links.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                links.Add(value);
            }
        }

        var report = new StringBuilder();
        report.AppendLine(
            $"page: {html.Length:N0} bytes, {words.Count:N0} words, bench " +
            $"{(effective > 0 ? effective : 0):N0}{(pageBench > 0 ? " (the page's own count)" : " (the gem's ladder count)")}");
        report.AppendLine($"  {rows.Count} known notables carried a figure ({asPercent} as a percentage, {asCount} as a count)");
        foreach (var row in rows.Take(5))
        {
            report.AppendLine($"  {row.Name}: {row.Count}");
        }

        if (links.Count > 0)
        {
            report.AppendLine("  cluster links: " + string.Join(" | ", links.Take(4)));
        }
        else
        {
            report.AppendLine("  cluster links: none in this page");
        }

        return new PageRead(rows, pageBench, links, report.ToString());
    }

    private static string Replace(string digits) => digits.Replace(",", string.Empty);

    /// <summary>The page as words: tags dropped, entities decoded, one space where a tag was.</summary>
    private static string PlainText(string html)
    {
        var builder = new StringBuilder(html.Length);
        var inTag = false;
        foreach (var character in html)
        {
            if (character == '<')
            {
                inTag = true;
                builder.Append(' ');
                continue;
            }

            if (character == '>')
            {
                inTag = false;
                continue;
            }

            if (!inTag)
            {
                builder.Append(character);
            }
        }

        return WebUtility.HtmlDecode(builder.ToString());
    }

    private static string Join(MatchCollection words, int start, int length)
    {
        var builder = new StringBuilder();
        for (var offset = 0; offset < length; offset++)
        {
            if (offset > 0)
            {
                builder.Append(' ');
            }

            builder.Append(words[start + offset].Value);
        }

        return builder.ToString();
    }
    /// <summary>The character pages a ladder page links to, in the order it lists them.</summary>
    public static IReadOnlyList<string> CharacterLinks(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return Array.Empty<string>();
        }

        var links = new List<string>();
        foreach (Match match in CharacterPattern.Matches(html))
        {
            var value = WebUtility.HtmlDecode(match.Groups[1].Value).TrimStart('/');
            if (value.Length > 0 && !links.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                links.Add(value);
            }
        }

        return links;
    }

    /// <summary>
    /// The cluster notables a page mentions, each counted once. Presence, not a figure: one character
    /// page says which jewels that build wears, and how many builds wear a notable is a tally this
    /// side does across pages.
    /// </summary>
    public static IReadOnlyList<string> NamesIn(string html, Func<string, bool>? isKnown)
    {
        if (string.IsNullOrWhiteSpace(html) || isKnown is null)
        {
            return Array.Empty<string>();
        }

        var words = WordPattern.Matches(PlainText(html));
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < words.Count; index++)
        {
            for (var length = Math.Min(5, words.Count - index); length >= 1; length--)
            {
                var candidate = Join(words, index, length);
                if (!isKnown(candidate))
                {
                    continue;
                }

                if (seen.Add(candidate))
                {
                    names.Add(candidate);
                }

                index += length - 1;
                break;
            }
        }

        return names;
    }

}
