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
public sealed record LadderNotableIndex(
    string DimensionId,
    int Matched,
    int Resolved,
    IReadOnlyList<LadderNotable> Rows)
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
    /// Buckets that are filters rather than spellings of what a build wears. They are skipped so
    /// a list of classes or main skills can never be mistaken for a list of passives.
    /// </summary>
    private static readonly string[] OtherBuckets =
    {
        "skills", "class", "classes", "ascendancy", "items", "weaponmode", "bandit", "pantheon",
        "keypassives", "masteries", "anointed", "timemachine", "heatmap", "atlasheatmap", "uniques",
        "minlevel", "maxlevel",
    };

    /// <summary>
    /// A bucket only counts as the passives one when it holds at least this many notables: a
    /// chance name-clash in some other bucket is not a ranking.
    /// </summary>
    private const int MinimumMatches = 3;

    /// <summary>
    /// Finds the passives bucket in <paramref name="response"/> and returns its cluster-jewel
    /// notables, heaviest first.
    /// </summary>
    /// <param name="isKnownNotable">
    /// True for a name that is a cluster-jewel notable. The knowledge lives with the app's mod
    /// tables, so it is passed in rather than duplicated here.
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
            return LadderNotableIndex.Empty;
        }

        var best = LadderNotableIndex.Empty;

        foreach (var dimension in response.Dimensions)
        {
            if (string.IsNullOrEmpty(dimension.DictionaryId) || OtherBuckets.Contains(dimension.Id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var resolved = response.ResolveDimension(dimension, dictionaries);
            var rows = new List<LadderNotable>();
            foreach (var (name, count) in resolved)
            {
                // the site sometimes sends a passive as [id_link]Name, the same markup the
                // character pages carry; the app's tables are keyed by the readable half
                var readable = ClusterJewelParser.ReadableName(name);
                if (count <= 0 || !isKnownNotable(readable))
                {
                    continue;
                }

                rows.Add(new LadderNotable { Name = readable, Count = count });
            }

            // the bucket with the most notables in it wins: the passives bucket holds a thousand
            // tree nodes and a few hundred cluster notables, a near-miss bucket holds two or three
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

        return best;
    }
}
