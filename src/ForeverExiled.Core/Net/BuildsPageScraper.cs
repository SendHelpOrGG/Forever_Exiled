using System.Net;
using System.Text.RegularExpressions;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Net;

/// <summary>
/// Reads the builds table out of poe.ninja's own HTML. The search API hands back protobuf and
/// rate-limits a per-skill crawl; the page is server-rendered, cached, and shows the same rows
/// with the same DPS column - so it is what a skill's ladder is read from.
/// </summary>
/// <remarks>
/// Parsing works off the character links rather than a table structure: each row is the slice
/// of markup between one character link and the next, and the numbers are found inside it. The
/// site's markup has changed shape before (table cells, then grid divs), and anchoring on the
/// one thing a row cannot do without - its link to the character - survives that.
/// </remarks>
public static partial class BuildsPageScraper
{
    /// <summary>The page the site itself shows for a league, optionally filtered to one skill.</summary>
    public static string PagePath(string leagueSlug, string? skill = null, string? sort = "dps")
    {
        var query = new List<string>();

        if (!string.IsNullOrWhiteSpace(skill))
        {
            query.Add("skills=" + Uri.EscapeDataString(skill));
        }

        if (!string.IsNullOrWhiteSpace(sort))
        {
            query.Add("sort=" + sort);
        }

        var page = $"poe1/builds/{leagueSlug}";
        return query.Count > 0 ? page + "?" + string.Join("&", query) : page;
    }

    /// <summary>
    /// How many characters the page says it found: "Found 5,834 characters." above the table. This is
    /// the site's own count of the population, and the only denominator any share on the page means.
    /// </summary>
    public static int ReadTotal(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return 0;
        }

        var match = FoundPattern().Match(Loose(html));
        return match.Success
               && int.TryParse(match.Groups[1].Value.Replace(",", string.Empty), out var total)
               && total > 1
            ? total
            : 0;
    }

    /// <summary>
    /// The main skills the page counts, with the builds behind each: the rail prints a share of the
    /// found characters per gem, and a share times that count is a count. Read from the markup the rail
    /// is built with - a data-filter-key naming the gem and a filter-percentage carrying its share -
    /// inside the Main Skills section only.
    /// </summary>
    public static List<(string Name, int Count, double Percent)> ReadSkills(string html, int total)
    {
        var skills = new List<(string, int, double)>();
        if (string.IsNullOrWhiteSpace(html) || total <= 0)
        {
            return skills;
        }

        var section = Rail(html, "Main Skills");
        if (section.Length == 0)
        {
            return skills;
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

            var name = System.Net.WebUtility.HtmlDecode(section[(open + 1)..close]).Trim();
            var next = section.IndexOf("data-filter-key=", close, StringComparison.OrdinalIgnoreCase);
            var span = next > close ? next : section.Length;
            var row = section[close..span];
            at = span;

            if (name.Length == 0 || !seen.Add(name))
            {
                continue;
            }

            // the share is printed in its own span, but a row can be missing that span - the gem the page
            // has selected prints a filled bar and no figure - and a rail that loses its most used row is
            // a rail that reports nothing above the floor whatever the floor is
            var percent = PercentIn(row);
            if (percent.Length == 0
                || !double.TryParse(
                    percent,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var share)
                || share <= 0)
            {
                continue;
            }

            // a gem's name is words: anything carrying a placeholder or a figure is affix text from a
            // rail that is not this one, and a sampling pass that visits those is visiting nothing
            if (name.Any(character => char.IsDigit(character) || character == '#' || character == '%')
                || name.Length < 2)
            {
                continue;
            }

            var count = (int)Math.Round(share / 100.0 * total);

            // the figure the page prints is kept as printed, not rebuilt from the count: a share that is
            // only ever reconstructed through a denominator this app guessed is a share it cannot defend
            // when the reader is looking at the site's own number beside it
            if (count > 0 || share > 0)
            {
                skills.Add((name, count, share));
            }
        }

        return skills;
    }

    /// <summary>The share a rail row prints: its own span when it has one, otherwise any figure in it.</summary>
    private static string PercentIn(string row)
    {
        var percentAt = row.IndexOf("filter-percentage", StringComparison.OrdinalIgnoreCase);
        if (percentAt >= 0)
        {
            var digits = row.IndexOf((char)62, percentAt);
            var value = new System.Text.StringBuilder();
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

            if (value.Length > 0)
            {
                return value.ToString();
            }
        }

        var match = AnyPercent().Match(Clean(row));
        return match.Success ? match.Groups["value"].Value : string.Empty;
    }

    /// <summary>
    /// Every row of the Main Skills rail as it stands: the name and the figures printed beside it, with an
    /// empty figure where the page prints none. Written to the log so a rail that comes back short or
    /// shares that do not survive the floor can be read as they are rather than argued about.
    /// </summary>
    public static List<(string Name, string Percent)> SkillRailNames(string html)
    {
        var rows = new List<(string, string)>();
        var section = Rail(html, "Main Skills");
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

            var name = System.Net.WebUtility.HtmlDecode(section[(open + 1)..close]).Trim();
            var next = section.IndexOf("data-filter-key=", close, StringComparison.OrdinalIgnoreCase);
            var span = next > close ? next : section.Length;
            var row = section[close..span];
            at = span;

            if (name.Length > 0 && seen.Add(name))
            {
                rows.Add((name, PercentIn(row)));
            }
        }

        return rows;
    }

    [GeneratedRegex(@"(?<value>\d+(?:\.\d+)?)\s*%")]
    private static partial Regex AnyPercent();

    /// <summary>
    /// The class shares the page prints above its ladder, for the filter it is showing: on a page
    /// filtered to one gem these are that gem's classes, not the league's. Read as the site prints
    /// them - a class name and the share beside it - because a page of a hundred ladder rows is not
    /// the population those percentages are of.
    /// </summary>
    public static List<(string Name, double Percent)> ReadClasses(string html)
    {
        var classes = new List<(string Name, double Percent)>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return classes;
        }

        var text = Loose(html);
        var stop = FoundPattern().Match(text) is { Success: true } found ? found.Index : Math.Min(text.Length, 60_000);
        var header = text[..stop];

        // the rail is the page's whole class list with a share after each: a name at the head of the
        // document that no percentage follows is a filter label, not a share
        var names = new[]
        {
            "Slayer", "Gladiator", "Champion", "Assassin", "Saboteur", "Trickster", "Deadeye",
            "Pathfinder", "Warden", "Elementalist", "Necromancer", "Occultist", "Inquisitor",
            "Hierophant", "Guardian", "Chieftain", "Berserker", "Juggernaut", "Ascendant",
            "Reliquarian", "Luminary",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var at = header.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                continue;
            }

            var tail = header[(at + name.Length)..Math.Min(header.Length, at + name.Length + 40)];
            var percent = System.Text.RegularExpressions.Regex.Match(
                tail.ToString(), @"([0-9]{1,3}(?:\.[0-9]{1,2})?)\s*%");

            if (!percent.Success
                || !double.TryParse(
                    percent.Groups[1].Value,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var share)
                || share <= 0)
            {
                continue;
            }

            if (seen.Add(name))
            {
                classes.Add((name, share));
            }
        }

        return classes.OrderByDescending(entry => entry.Percent).ToList();
    }

    /// <summary>
    /// One rail's own list, found by the heading that titles it rather than by the heading that follows
    /// it. Bounding a rail from the next heading out is how the main-skill rail swallowed the passives
    /// and item rails - and their keys are notables, item names and affix text, which is how a sampling
    /// pass came to be reading a line about allies and cold damage as if it were a skill gem.
    /// </summary>
    private static string Rail(string html, string heading)
    {
        var marker = "data-filter-list";
        var at = 0;
        while ((at = html.IndexOf(marker, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var open = html.IndexOf('>', at);
            if (open < 0)
            {
                break;
            }

            var next = html.IndexOf(marker, open, StringComparison.OrdinalIgnoreCase);
            var block = html[open..(next > open ? next : html.Length)];

            // the heading is the nearest title="<heading>" before this list, and it has to be near:
            // a page away is a different rail
            var from = Math.Max(0, at - 4000);
            var header = html[from..at];
            if (header.LastIndexOf("title=\"" + heading + "\"", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return block;
            }

            at = open;
        }

        return string.Empty;
    }

    /// <summary>The page as words: tags become spaces, so a number wrapped in &lt;b&gt; still reads.</summary>
    private static string Loose(string html)
    {
        var builder = new System.Text.StringBuilder(html.Length);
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

        return System.Net.WebUtility.HtmlDecode(builder.ToString());
    }

    /// <summary>
    /// The ladder rows in the page, highest DPS first. A row whose DPS cannot be identified is
    /// dropped rather than guessed: a list sorted on a wrong number is worse than a short one.
    /// </summary>
    public static List<BuildRef> ParseBuilds(string html, string? skillFallback = null)
    {
        var builds = new List<BuildRef>();

        if (string.IsNullOrWhiteSpace(html))
        {
            return builds;
        }

        // the column the page calls DPS, counted off its own header: the cells are not in a fixed order
        // across pages, and guessing a position is how a ranking ends up sorted by hit points
        var dpsColumn = DpsColumn(html);

        var links = CharacterLink().Matches(html);
        for (var index = 0; index < links.Count; index++)
        {
            var link = links[index];
            var start = link.Index + link.Length;
            var end = index + 1 < links.Count
                ? links[index + 1].Index
                : Math.Min(html.Length, start + 800);

            if (end <= start)
            {
                continue;
            }

            var build = ParseRow(html[start..end], link, skillFallback, dpsColumn);
            if (build is not null)
            {
                builds.Add(build);
            }
        }

        return builds
            .OrderByDescending(build => build.Dps)
            .ToList();
    }

    /// <summary>The column the page's own header calls DPS, or -1 when the header cannot be read.</summary>
    private static int DpsColumn(string html)
    {
        var open = html.IndexOf("<thead", StringComparison.OrdinalIgnoreCase);
        var close = open < 0 ? -1 : html.IndexOf("</thead", open, StringComparison.OrdinalIgnoreCase);
        if (open < 0 || close < 0)
        {
            return -1;
        }

        var header = html[open..close];
        var cells = Cells(header);
        for (var index = 0; index < cells.Count; index++)
        {
            var text = Clean(cells[index]);
            if (text.StartsWith("DPS", StringComparison.OrdinalIgnoreCase)
                || text.EndsWith("DPS", StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>The row's cells, in order, as markup.</summary>
    private static List<string> Cells(string html)
    {
        var cells = new List<string>();
        var at = 0;
        while (true)
        {
            var open = html.IndexOf("<td", at, StringComparison.OrdinalIgnoreCase);
            if (open < 0)
            {
                break;
            }

            var head = html.IndexOf('>', open);
            var close = head < 0 ? -1 : html.IndexOf("</td", head, StringComparison.OrdinalIgnoreCase);
            if (head < 0 || close < 0)
            {
                break;
            }

            cells.Add(html[(head + 1)..close]);
            at = close;
        }

        return cells;
    }

    /// <summary>The figure printed in one cell, as a number. Zero when the cell carries none.</summary>
    private static double DpsFromCell(string cell)
    {
        // the largest figure in the cell: it also holds the skill's icon and its inline widths, and the
        // damage figure is the only number in it large enough to be one
        var best = 0.0;
        foreach (Match match in TextToken().Matches(cell))
        {
            var value = match.Groups["value"].Value.Trim();
            if (value.Length == 0)
            {
                continue;
            }

            var parsed = DpsParser.Parse(value);
            if (parsed > best)
            {
                best = parsed;
            }
        }

        return best;
    }

    /// <summary>
    /// The first ladder row's cells as text, one per line. A figure that disagrees with the page is a
    /// question about which cell it came from, and this is the answer in five lines.
    /// </summary>
    public static string RowCells(string html)
    {
        var link = CharacterLink().Match(html);
        if (!link.Success)
        {
            return string.Empty;
        }

        var start = link.Index + link.Length;
        var end = Math.Min(html.Length, start + 1600);
        var cells = Cells(html[start..end]);
        if (cells.Count == 0)
        {
            return $"no <td> cells in the first row; markup begins: {Clean(html[start..Math.Min(end, start + 300)])}";
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine($"header says DPS is column {DpsColumn(html)} (0-based)");
        for (var index = 0; index < cells.Count; index++)
        {
            builder.AppendLine($"  [{index}] {Clean(cells[index])}");
        }

        return builder.ToString();
    }

    private static BuildRef? ParseRow(string rowHtml, Match link, string? skillFallback, int dpsColumn)
    {
        // the gem icon sits at the end of the DPS cell, so the number just before it is the
        // DPS - the life / ES / EHP cells also carry "8.6k" style values and come first
        var gemIndex = rowHtml.IndexOf("/Gems/", StringComparison.OrdinalIgnoreCase);

        var tokens = TextToken().Matches(rowHtml)
            .Select(match => new Token(match.Groups["value"].Value.Trim(), match.Index))
            .Where(token => token.Value.Length > 0)
            .ToList();

        // The DPS is the figure in the cell that carries the gem icon. It used to be "the token before
        // the icon", which is only the same thing when the figure and the icon share a cell - and when
        // they do not, the token before the icon is the previous column, so the ladder was ranked by
        // effective hit points and read 235K where the page prints 426M.
        // The cell that carries a gem icon is the DPS cell: the site serves gem art from web.poecdn.com and
        // every other icon in a row - class, keystones - from assets.poe.ninja. That is a fact about the
        // row rather than a position, which is what the previous readings kept getting wrong: the figure
        // was take from the cell beside an icon that has a column of its own, and read as 235K next to a
        // page printing 176B.
        var cells = Cells(rowHtml);
        var iconCell = cells.FindIndex(cell =>
            cell.Contains("web.poecdn.com", StringComparison.OrdinalIgnoreCase));

        double dps = iconCell >= 0 ? DpsFromCell(cells[iconCell]) : 0;
        if (dps <= 0 && dpsColumn >= 0 && dpsColumn < cells.Count)
        {
            dps = DpsFromCell(cells[dpsColumn]);
        }
        if (dps <= 0 && gemIndex >= 0)
        {
            var cellStart = rowHtml.LastIndexOf("</td>", Math.Max(0, gemIndex - 1), StringComparison.OrdinalIgnoreCase);
            var cellEnd = rowHtml.IndexOf("</td>", gemIndex, StringComparison.OrdinalIgnoreCase);
            var cell = cellStart < 0
                ? rowHtml[..(cellEnd < 0 ? rowHtml.Length : cellEnd)]
                : rowHtml[(cellStart + 5)..(cellEnd < 0 ? rowHtml.Length : cellEnd)];

            var inCell = TextToken().Matches(cell)
                .Select(match => match.Groups["value"].Value.Trim())
                .Where(value => value.Length > 0)
                .ToList();

            // the figure sits beside the icon in its own cell; when the icon's cell holds no figure, the
            // column before it is that row's number, which is the same reading the old anchor made
            var figure = inCell.LastOrDefault(value => UnitSuffix().IsMatch(value) || char.IsDigit(value[0]));
            if (figure is null && cellStart > 0)
            {
                var previous = tokens.LastOrDefault(token => token.Index < cellStart);
                figure = previous?.Value;
            }

            if (figure is not null)
            {
                dps = DpsParser.Parse(figure);
            }
        }

        // without a gem icon there is no anchor for the DPS cell, so fall back to the first
        // number with a size suffix - but only then: with an anchor, a suffixed number is
        // likelier to be the EHP cell than a DPS value, and guessing there is how a ladder
        // ends up ordered by hit points
        if (dps <= 0 && gemIndex < 0)
        {
            var suffixed = tokens.FirstOrDefault(token => UnitSuffix().IsMatch(token.Value));
            if (suffixed is not null)
            {
                dps = DpsParser.Parse(suffixed.Value);
            }
        }

        if (dps <= 0)
        {
            return null;
        }

        var level = 0;
        foreach (var token in tokens)
        {
            if (int.TryParse(token.Value, out var parsed) && parsed is >= 1 and <= 100)
            {
                level = parsed;
                break;
            }
        }

        var skill = ImageAltContaining("/Gems/", rowHtml);
        if (skill.Length == 0)
        {
            skill = ImageNameContaining("/Gems/", rowHtml);
        }

        if (skill.Length == 0)
        {
            skill = skillFallback ?? string.Empty;
        }

        var className = ImageAltContaining("/classes/", rowHtml);
        if (className.Length == 0)
        {
            className = ImageNameContaining("/classes/", rowHtml);
        }

        return new BuildRef
        {
            Name = WebUtility.UrlDecode(link.Groups["name"].Value),
            Account = WebUtility.UrlDecode(link.Groups["account"].Value),
            ClassName = className,
            MainSkill = skill,
            Level = level,
            Dps = dps,
        };
    }

    /// <summary>The alt text of the first image whose src contains <paramref name="pathPart"/>.</summary>
    private static string ImageAltContaining(string pathPart, string html)
    {
        foreach (Match image in ImageTag().Matches(html))
        {
            if (!Src(image.Value).Contains(pathPart, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var alt = Clean(Alt(image.Value));
            if (alt.Length > 0)
            {
                return alt;
            }
        }

        return string.Empty;
    }

    /// <summary>"FrostFury" for an image with no alt text - readable, if not perfect.</summary>
    private static string ImageNameContaining(string pathPart, string html)
    {
        foreach (Match image in ImageTag().Matches(html))
        {
            var src = Src(image.Value);
            if (!src.Contains(pathPart, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var file = src.Split('/').LastOrDefault() ?? string.Empty;
            var stem = file.Contains('.') ? file[..file.LastIndexOf('.')] : file;
            if (stem.Length > 0)
            {
                return Clean(stem);
            }
        }

        return string.Empty;
    }

    private static string Src(string tag) => Attribute(tag, "src");

    private static string Alt(string tag) => Attribute(tag, "alt");

    private static string Attribute(string tag, string name)
    {
        var match = Regex.Match(
            tag,
            "\\b" + Regex.Escape(name) + "\\s*=\\s*\"(?<value>[^\"]*)\"",
            RegexOptions.IgnoreCase);

        return match.Success ? match.Groups["value"].Value : string.Empty;
    }

    /// <summary>
    /// The path part of a link, so the reader can navigate it: a page hands back absolute URLs with a
    /// fragment and a query on them, and neither belongs in a navigation this app builds itself.
    /// </summary>
    private static string ServerPath(string href)
    {
        var trimmed = href.Trim().TrimStart('/');
        try
        {
            return href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? new Uri(href).AbsolutePath.TrimStart('/')
                : trimmed.Split('#')[0].Split('?')[0];
        }
        catch (UriFormatException)
        {
            // a link this app cannot parse is a link it cannot navigate; the caller sees no path
            return trimmed.Split('#')[0].Split('?')[0];
        }
    }

    private static string Clean(string text) =>
        Regex.Replace(WebUtility.HtmlDecode(text).Replace('\u00A0', ' '), @"\s+", " ").Trim();

    private sealed record Token(string Value, int Index);

    [GeneratedRegex(@"Found[\s\u00a0]+([0-9][0-9,\s]*?)[\s\u00a0]*characters", RegexOptions.IgnoreCase)]
    private static partial Regex FoundPattern();

    [GeneratedRegex(@"/character/(?<account>[^/"":?#]+)/(?<name>[^/"":?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterLink();

    /// <summary>A row's link to a character page, whole: the id after the account lives in the path.</summary>
    [GeneratedRegex(@"href=""(?<path>[^""]*?/character/[^""#?]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterHref();

    /// <summary>
    /// The first ladder row's own markup. A figure that does not match the page is a question about one
    /// row's cells, and a few hundred characters of that row answer it without a screenshot.
    /// </summary>
    public static string FirstRowHtml(string html, int length = 1800)
    {
        var link = CharacterLink().Match(html);
        if (!link.Success)
        {
            return string.Empty;
        }

        var start = Math.Max(0, link.Index - 400);
        return html[start..Math.Min(html.Length, start + length)];
    }

    /// <summary>
    /// The builds a ladder page links to, in the order the page prints them. The page is served in the
    /// order its sort asked for, so this list is the ranking itself and not a sample of it: a build
    /// taken from the front of it is on the page the reader is looking at, in the row they can see.
    /// </summary>
    public static List<BuildRef> ReadCharacterRefs(string html)
    {
        var refs = new List<BuildRef>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return refs;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in CharacterHref().Matches(html))
        {
            var href = WebUtility.HtmlDecode(match.Groups["path"].Value).Trim();
            if (href.Length == 0)
            {
                continue;
            }

            // the id after the account is part of the path and none of the row's text: keep the whole
            // href and read the two names back out of it for display only
            var at = href.IndexOf("/character/", StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                continue;
            }

            var rest = href[(at + "/character/".Length)..];
            var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var account = parts[0].Trim();
            var name = parts[1].Trim();
            if (account.Length == 0 || name.Length == 0 || !seen.Add($"{account}/{name}"))
            {
                continue;
            }

            refs.Add(new BuildRef
            {
                Account = account,
                Name = name,
                PagePath = ServerPath(href),
            });
        }

        return refs;
    }

    /// <summary>The visible text between two tags - one cell's worth of markup.</summary>
    [GeneratedRegex(@">\s*(?<value>[^<>]+?)\s*<", RegexOptions.Singleline)]
    private static partial Regex TextToken();

    [GeneratedRegex(@"[\d.,]+\s*[kmbgKMBG]\b")]
    private static partial Regex UnitSuffix();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ImageTag();
}
