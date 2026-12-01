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
    /// <summary>The page's own count of the builds it is showing: "Found 5,834 characters."</summary>
    private static readonly Regex FoundPattern =
        new(@"Found[\s\u00a0]+([0-9][0-9,\s]*?)[\s\u00a0]*characters", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The notable ranking the builds page prints down its left rail: a PASSIVES block with a
    /// "Cluster" selector in it, one name and one percentage per row, and an ANOINTED PASSIVES block
    /// underneath that is a different population and must not be read as one of them.
    /// </summary>
    public static PageRead ReadPassives(
        string html,
        Func<string, bool>? isKnown,
        Func<string, string?>? canonical)
    {
        if (string.IsNullOrWhiteSpace(html) || isKnown is null)
        {
            return Empty;
        }

        var text = PlainText(html);
        var bench = 0;
        var found = FoundPattern.Match(text);
        if (found.Success && int.TryParse(Replace(found.Groups[1].Value), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) && parsed > 1)
        {
            bench = parsed;
        }

        // the rail's rows carry the name in an attribute and the share in its own span, so the
        // markup can be read exactly instead of inferred from word runs
        // the rail reports whichever variant its selector is showing, and the page opens that selector
        // on the keystones - so a row counts only when it names a cluster notable. This is the reading
        // that keeps "Supreme Ostentation" out of a jewel's notables: no jewel can roll a keystone.
        var rowsInRail = ReadFilterRows(html, bench);
        var marked = rowsInRail
            .Where(row => isKnown(row.Name))
            .GroupBy(row => canonical?.Invoke(row.Name) ?? row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new LadderNotable
            {
                Name = group.Key,
                // the same notable can be printed twice under two spellings; its share is the larger
                // of the two, never their sum, because a sum can pass the bench the page states
                Count = group.Max(row => row.Count),
            })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .ToList();

        if (marked.Count > 0)
        {
            var markedReport = new StringBuilder();
            markedReport.AppendLine(
                $"passives: bench {bench:N0}, {marked.Count} notables from data-filter-key, " +
                $"{rowsInRail.Count - marked.Count} rows that are not cluster notables dropped");
            foreach (var row in marked.Take(5))
            {
                markedReport.AppendLine($"  {row.Name}: {row.Count}");
            }

            return new PageRead(marked, bench, Array.Empty<string>(), markedReport.ToString());
        }

        var window = PassivesWindow(text);
        if (window.Length == 0)
        {
            return new PageRead(Array.Empty<LadderNotable>(), bench, Array.Empty<string>(), "passives: no PASSIVES block on the page");
        }

        var words = WordPattern.Matches(window);
        var best = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rowsRead = 0;

        for (var index = 0; index < words.Count; index++)
        {
            for (var length = Math.Min(5, words.Count - index); length >= 1; length--)
            {
                var candidate = Join(words, index, length);
                if (!isKnown(candidate))
                {
                    continue;
                }

                var after = words[index + length - 1].Index + words[index + length - 1].Length;
                var tail = window[after..Math.Min(window.Length, after + 60)];
                var percent = PercentPattern.Match(tail);
                if (!percent.Success
                    || !double.TryParse(percent.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var share)
                    || share <= 0
                    || share > 100
                    || bench <= 0)
                {
                    continue;
                }

                var count = (int)Math.Round(share / 100.0 * bench);
                if (count <= 0 || count >= bench)
                {
                    // 100% of the ladder is the page's denominator being read back, not a tally
                    index += length - 1;
                    break;
                }

                rowsRead++;
                var label = canonical?.Invoke(candidate) ?? candidate;
                if (!best.TryGetValue(label, out var known) || count > known)
                {
                    best[label] = count;
                }

                index += length - 1;
                break;
            }
        }

        var rows = best
            .Select(pair => new LadderNotable { Name = pair.Key, Count = pair.Value })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .ToList();

        var report = new StringBuilder();
        report.AppendLine($"passives: bench {bench:N0}, {rowsRead} rows with a share, {rows.Count} named");
        foreach (var row in rows.Take(5))
        {
            report.AppendLine($"  {row.Name}: {row.Count}");
        }

        return new PageRead(rows, bench, Array.Empty<string>(), report.ToString());
    }

    /// <summary>
    /// The passives rail's rows, read from the markup the site builds them with: each row is a
    /// <c>data-filter-key</c> naming the notable and a <c>filter-percentage</c> span carrying its
    /// share. Only the Passives section is looked at, because the item and main-skill rails use the
    /// same two attributes for populations that are not notables at all.
    /// </summary>
    /// <summary>
    /// Every row the passives section currently prints, unfiltered: the name and the share beside it,
    /// exactly as the document holds them. This is the rail as the page handed it over, which is the only
    /// thing that can settle whether a short list is the viewport's or this app's filtering.
    /// </summary>
    public static List<(string Name, string Percent)> RailNames(string html)
    {
        var rows = new List<(string, string)>();
        var section = PassivesSection(html);
        if (section.Length == 0)
        {
            return rows;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var at = 0;
        while ((at = section.IndexOf("data-filter-key=", at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var open = section.IndexOf((char)34, at);
            var close = open < 0 ? -1 : section.IndexOf((char)34, open + 1);
            if (open < 0 || close < 0)
            {
                break;
            }

            var name = WebUtility.HtmlDecode(section[(open + 1)..close]).Trim();
            var next = section.IndexOf("data-filter-key=", close, StringComparison.OrdinalIgnoreCase);
            var span = next > close ? next : section.Length;
            var row = section[close..span];
            at = span;

            if (name.Length == 0 || !seen.Add(name))
            {
                continue;
            }

            var percentAt = row.IndexOf("filter-percentage", StringComparison.OrdinalIgnoreCase);
            var percent = string.Empty;
            if (percentAt >= 0)
            {
                var digits = row.IndexOf((char)62, percentAt);
                var end = digits < 0 ? -1 : row.IndexOf((char)60, digits + 1);
                if (digits >= 0 && end > digits)
                {
                    percent = WebUtility.HtmlDecode(row[(digits + 1)..end]).Trim();
                }
            }

            rows.Add((name, percent));
        }

        return rows;
    }

    private static List<LadderNotable> ReadFilterRows(string html, int bench)
    {
        var rows = new List<LadderNotable>();
        if (bench <= 0)
        {
            return rows;
        }

        var section = PassivesSection(html);
        if (section.Length == 0)
        {
            return rows;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var at = 0;
        while ((at = section.IndexOf("data-filter-key=", at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var open = section.IndexOf((char)34, at);
            var close = open < 0 ? -1 : section.IndexOf((char)34, open + 1);
            if (open < 0 || close < 0)
            {
                break;
            }

            var name = WebUtility.HtmlDecode(section[(open + 1)..close]).Trim();

            // the percentage belongs to this row: the next row starts at the next attribute
            var next = section.IndexOf("data-filter-key=", close, StringComparison.OrdinalIgnoreCase);
            var span = next > close ? next : section.Length;
            var row = section[close..span];

            var percentAt = row.IndexOf("filter-percentage", StringComparison.OrdinalIgnoreCase);
            at = span;

            if (name.Length == 0 || percentAt < 0 || !seen.Add(name))
            {
                continue;
            }

            var digits = row.IndexOf((char)62, percentAt);
            var value = new StringBuilder();
            for (var index = digits + 1; index >= 1 && index < row.Length; index++)
            {
                var character = row[index];
                if (char.IsDigit(character) || character == '.')
                {
                    value.Append(character);
                }
                else if (value.Length > 0)
                {
                    break;
                }
            }

            if (value.Length == 0
                || !double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var share)
                || share <= 0
                || share >= 100)
            {
                continue;
            }

            var count = (int)Math.Round(share / 100.0 * bench);
            if (count > 0)
            {
                rows.Add(new LadderNotable { Name = name, Count = count });
            }
        }

        return rows
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .Take(60)
            .ToList();
    }

    /// <summary>
    /// The Passives section and nothing else: from its heading to the block that follows, which is the
    /// anointed passives rail with percentages of its own.
    /// </summary>
    private static string PassivesSection(string html)
    {
        // the rail's own list, found by the heading that titles it: bounding it from the following
        // heading out instead is how the passives read swallowed the anointed rail, whose percentages
        // are of a different population
        const string marker = "data-filter-list";
        var at = 0;
        while ((at = html.IndexOf(marker, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var open = html.IndexOf((char)62, at);
            if (open < 0)
            {
                return string.Empty;
            }

            var next = html.IndexOf(marker, open, StringComparison.OrdinalIgnoreCase);
            var block = html[open..(next > open ? next : html.Length)];

            var from = Math.Max(0, at - 4000);
            if (html[from..at].Contains("title=\"Passives\"", StringComparison.OrdinalIgnoreCase))
            {
                return block;
            }

            at = open;
        }

        return string.Empty;
    }

    /// <summary>
    /// The text between the PASSIVES heading and the block that follows it. Bounded because the rest
    /// of the rail - anointed passives, items, main skills - prints percentages of its own, and a
    /// window that ran on would credit the notables with somebody else's shares.
    /// </summary>
    private static string PassivesWindow(string text)
    {
        var start = text.IndexOf("PASSIVES", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return string.Empty;
        }

        var end = text.Length;
        foreach (var stop in new[] { "ANOINTED PASSIVES", "ITEMS", "MAIN SKILLS" })
        {
            var at = text.IndexOf(stop, start + 8, StringComparison.OrdinalIgnoreCase);
            if (at > start && at < end)
            {
                end = at;
            }
        }

        // the block is a rail: a few hundred characters is a full panel, and a page whose headings
        // never repeat would otherwise hand the whole document to the scan
        end = Math.Min(end, start + 4000);
        return text[start..end];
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
