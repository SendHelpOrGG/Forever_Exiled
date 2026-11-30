using System.Text;
using System.Text.RegularExpressions;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Net;

/// <summary>
/// One notable's usage over a skill's whole ladder, as poe.ninja counts it.
/// </summary>
/// <param name="DimensionId">
/// Which bucket of the search response carried it, e.g. <c>passives</c>. Kept for the log line:
/// nothing downstream branches on it, because the id is the site's to rename.
/// </param>
/// <param name="Matched">Entries the dimension held that are cluster-jewel notables.</param>
/// <param name="Resolved">Entries the dimension held in total, matched or not.</param>
/// <param name="Rows">The matched notables, heaviest first.</param>
/// <param name="Report">
/// What every bucket held, one line each. Read when a response carries no notables and the card has to
/// stay on the sample: the reason is either "the site did not send one" or "it sent one and this does
/// not recognise it", and only the response can say which.
/// </param>
public sealed record LadderNotableIndex(
    string DimensionId,
    int Matched,
    int Resolved,
    IReadOnlyList<LadderNotable> Rows,
    string Report = "")
{
    public static readonly LadderNotableIndex Empty = new(string.Empty, 0, 0, Array.Empty<LadderNotable>());

    public bool HasRows => Rows.Count > 0;
}

/// <summary>
/// Reads the per-notable usage poe.ninja publishes for a skill out of a search response.
///
/// The site's builds page draws its "most used notables" card from numbers it has already
/// computed over every build of the gem — it does not open one character per row, and neither
/// should the app. Those numbers travel in the same response as the ladder rows, as one of the
/// response's dimensions: an aggregate bucket of dictionary indices, resolved through the
/// dictionary that travels beside it. Which bucket holds passives is the site's to name, so it
/// is found rather than hard-coded — the one whose entries turn out to be cluster-jewel notables.
///
/// Nothing here counts anything. The counts are the site's, over the filter that was asked for,
/// which for a per-skill search is every build of that gem.
/// </summary>
public static class LadderNotables
{
    /// <summary>
    /// Buckets that are filters over things a build is made of rather than over the passives it
    /// allocates. They are skipped so a list of classes or main skills can never be mistaken for a
    /// list of notables — although the match count would refuse them anyway, which is why the list is
    /// short: a bucket wrongly skipped here is a card that never fills.
    /// </summary>
    private static readonly string[] OtherBuckets =
    {
        "skills", "class", "classes", "ascendancy", "items", "weaponmode", "bandit", "pantheon",
        "timemachine", "heatmap", "atlasheatmap", "uniques", "minlevel", "maxlevel",
    };

    /// <summary>
    /// A bucket only counts as the passives one when it holds at least this many notables: a
    /// chance name-clash in some other bucket is not a ranking.
    /// </summary>
    private const int MinimumMatches = 3;

    private static readonly Regex Separators = new("[_\\-]+", RegexOptions.Compiled);

    private static readonly Regex CamelHump = new("(?<=[a-z0-9])(?=[A-Z])", RegexOptions.Compiled);

    /// <summary>
    /// Finds the passives bucket in <paramref name="response"/> and returns its cluster-jewel
    /// notables, heaviest first.
    /// </summary>
    /// <param name="isKnownNotable">
    /// True for a name that is a cluster-jewel notable. The knowledge lives with the app's mod
    /// tables, so it is passed in rather than duplicated here. It is expected to be forgiving about
    /// case and separators: a ladder list may key a node as <c>storm_drinker</c> where the item text
    /// an hour earlier read "Storm Drinker".
    /// </param>
    /// <param name="keep">How many rows to carry; the card prints a dozen.</param>
    public static LadderNotableIndex Read(
        SearchResponse response,
        IReadOnlyDictionary<string, string[]> dictionaries,
        Func<string, bool>? isKnownNotable,
        int keep = 60)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (isKnownNotable is null || keep <= 0)
        {
            return LadderNotableIndex.Empty with { Report = "no notable table was supplied, so nothing could be matched" };
        }

        var best = LadderNotableIndex.Empty;
        var report = new StringBuilder();
        report.Append("response: ")
            .Append(response.Total)
            .Append(" builds, ")
            .Append(response.Dimensions.Count)
            .Append(" buckets, ")
            .Append(response.DictionaryHashes.Count)
            .Append(" dictionaries, ")
            .Append(response.RowCount)
            .Append(" rows")
            .AppendLine();

        foreach (var dimension in response.Dimensions)
        {
            if (string.IsNullOrEmpty(dimension.DictionaryId))
            {
                // a bucket with no dictionary cannot be read at all, and saying so is the whole point
                // of the report: it is the difference between "the site sent no passives" and "the
                // parser lost the id of the table they index into"
                report.Append("  bucket \"").Append(dimension.Id).Append("\" dict (none) ")
                    .Append(dimension.Counts.Count).Append(" entries — unreadable").AppendLine();
                continue;
            }

            if (OtherBuckets.Contains(dimension.Id, StringComparer.OrdinalIgnoreCase))
            {
                report.Append("  bucket \"").Append(dimension.Id).Append("\" dict \"").Append(dimension.DictionaryId)
                    .Append("\" ").Append(dimension.Counts.Count).Append(" entries — skipped as a filter bucket")
                    .AppendLine();
                continue;
            }

            var hasDictionary = dictionaries.TryGetValue(dimension.DictionaryId, out var values);
            var resolved = response.ResolveDimension(dimension, dictionaries);
            var rows = new List<LadderNotable>();
            var samples = new List<string>();

            foreach (var (name, count) in resolved)
            {
                // the site sometimes sends a passive as [id_link]Name, the same markup the character
                // pages carry, and a ladder list may key it as an id instead of a name; both are
                // reduced to something a reader would recognise before they are matched
                var display = Displayable(name);
                if (count <= 0 || !isKnownNotable(display))
                {
                    if (samples.Count < 4)
                    {
                        samples.Add(display.Length > 0 ? display : "(blank)");
                    }

                    continue;
                }

                if (samples.Count < 4)
                {
                    samples.Add(display);
                }

                rows.Add(new LadderNotable { Name = display, Count = count });
            }

            report.Append("  bucket \"").Append(dimension.Id).Append("\" dict \"").Append(dimension.DictionaryId)
                .Append(hasDictionary ? $"\" ({values?.Length ?? 0} values)" : "\" (dictionary missing)")
                .Append(' ').Append(dimension.Counts.Count).Append(" entries, ")
                .Append(rows.Count).Append(" notables");
            if (samples.Count > 0)
            {
                report.Append(" — ").Append(string.Join(", ", samples));
            }

            report.AppendLine();

            // the bucket with the most notables in it wins: the passives bucket holds a thousand tree
            // nodes and a few hundred cluster notables, a near-miss bucket holds two or three
            if (rows.Count < MinimumMatches || rows.Count <= best.Matched)
            {
                continue;
            }

            rows.Sort((left, right) => right.Count.CompareTo(left.Count));
            if (rows.Count > keep)
            {
                rows.RemoveRange(keep, rows.Count - keep);
            }

            best = new LadderNotableIndex(dimension.Id, rows.Count, resolved.Count, rows);
        }

        return best with { Report = report.ToString() };
    }

    /// <summary>
    /// A name as a reader would write it. Item text arrives ready to print; an id does not, so
    /// <c>storm_drinker</c> and <c>StormDrinker</c> both come out as <c>Storm Drinker</c>. A name that
    /// already has spaces is never touched — "Fuel the Fight" keeps its lower-case "the", which a
    /// capitalise-every-word pass would spoil.
    /// </summary>
    public static string Displayable(string? raw)
    {
        var readable = ClusterJewelParser.ReadableName(raw ?? string.Empty).Trim();

        // a passive can also arrive as the game's mod id, "affliction_notable_storm_drinker", where the
        // name is the tail after "notable"; the head is the pool it belongs to and belongs to the tables,
        // not to a card
        var marker = readable.LastIndexOf("notable", StringComparison.OrdinalIgnoreCase);
        if (marker > 0 && (readable[marker - 1] == '_' || readable[marker - 1] == '-'))
        {
            var tail = readable[(marker + "notable".Length)..].Trim('_', '-', ' ');
            if (tail.Length > 0)
            {
                readable = tail;
            }
        }

        if (readable.Length == 0 || readable.Contains(' '))
        {
            return readable;
        }

        var spaced = Separators.Replace(readable, " ");
        spaced = CamelHump.Replace(spaced, " ").Trim();
        if (!spaced.Contains(' '))
        {
            return readable;
        }

        var words = spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            words[i] = char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
        }

        return string.Join(' ', words);
    }
}
