using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// How a skill's builds are split across ascendancies.
///
/// The denominator is the builds we have for that skill, not the number of builds the skill has in
/// the league. Dividing by the league figure is what made the chips read "Slayer · 5%" while the
/// site said 34%: the ladder hands back a page of builds, so counting them against the whole
/// population diluted every share by however much of the skill we never see, and the shares could
/// not add up to 100. "66% of this skill's builds" only means something if the build it is a share
/// of is in the numerator's world.
/// </summary>
public static class ClassShares
{
    /// <summary>The distribution over the rows given, best first, adding up to 100.</summary>
    public static List<ClassShare> From(IEnumerable<BuildRef> rows, int cap = 6)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var classed = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.ClassName))
            .ToList();

        if (classed.Count == 0)
        {
            return new List<ClassShare>();
        }

        return classed
            .GroupBy(row => row.ClassName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ClassShare
            {
                Name = group.First().ClassName,
                Count = group.Count(),
                Percent = group.Count() * 100.0 / classed.Count,
            })
            .OrderByDescending(share => share.Count)
            .ThenByDescending(share => share.Percent)
            .Take(cap)
            .ToList();
    }

    /// <summary>
    /// Recomputes percentages that were written against the league-wide build count.
    ///
    /// Snapshots saved by an older build hold those diluted figures, and the JSON is the only place
    /// the chips read from — so a cached league would keep showing 5% until it happened to be
    /// re-synced. The counts were never diluted, so the shares can be recovered from them exactly.
    /// </summary>
    public static void Repair(SnapshotDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        foreach (var skill in document.Skills)
        {
            Repair(skill);
        }
    }

    /// <summary>The same repair for one skill, so a single card can be fixed on its own.</summary>
    public static void Repair(SkillStat skill)
    {
        ArgumentNullException.ThrowIfNull(skill);

        var classed = skill.Classes.Where(share => share.Count > 0).ToList();
        if (classed.Count == 0)
        {
            return;
        }

        var total = classed.Sum(share => share.Count);
        if (total <= 0)
        {
            return;
        }

        foreach (var share in classed)
        {
            share.Percent = share.Count * 100.0 / total;
        }

        skill.Classes = classed
            .OrderByDescending(share => share.Count)
            .ThenByDescending(share => share.Percent)
            .ToList();
    }
}
