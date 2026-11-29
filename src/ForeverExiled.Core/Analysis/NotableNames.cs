using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// Repairs notable names that were stored with the item text's markup still attached.
///
/// poe.ninja began sending a passive as <c>[affliction_notable_ancestral_echo]Ancestral Echo</c> — an id
/// link and then the name — and the parser copied the whole token through, so combination titles read
/// "[affliction_notable_ancestral_echo]Ancestral Echo" and every lookup that goes by name (the notable's
/// effect text, its weight in the pool) missed. The parser now keeps the readable half, but a snapshot
/// saved before that fix still holds the marked-up strings, and those are what the screens read from.
/// Names are the only thing that was wrong, so the document is repaired in place on load rather than
/// thrown away: a league stays analysable without another crawler pass.
/// </summary>
public static class NotableNames
{
    /// <summary>Rewrites every stored notable through <see cref="ClusterJewelParser.ReadableName"/>.</summary>
    public static void Repair(SnapshotDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        foreach (var character in document.Characters)
        {
            foreach (var jewel in character.ClusterJewels)
            {
                Repair(jewel);
            }
        }
    }

    /// <summary>The same repair for one jewel, so a single card can be fixed on its own.</summary>
    public static void Repair(ClusterJewel jewel)
    {
        ArgumentNullException.ThrowIfNull(jewel);

        jewel.Notables = jewel.Notables
            .Select(ClusterJewelParser.ReadableName)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>True when a name still carries markup — what the gate looks for.</summary>
    public static bool HasMarkup(string? name) =>
        name is not null && (name.Contains('[') || name.Contains(']') || name.Contains('|'));
}
