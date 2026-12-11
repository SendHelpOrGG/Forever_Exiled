using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// Repairs notable names that were stored with the item text's markup still attached.
///
/// A source can send a passive as <c>[affliction_notable_ancestral_echo]Ancestral Echo</c> — an id link
/// and then the name — and a document that copies the token through verbatim makes combination titles
/// read "[affliction_notable_ancestral_echo]Ancestral Echo", missing every lookup that goes by name (the
/// notable's effect text, its weight in the pool). <see cref="JewelText.ReadableName"/> keeps the
/// readable half; this repairs the strings an older document already holds, so a document stays
/// analysable instead of being thrown away.
/// </summary>
public static class NotableNames
{
    /// <summary>Rewrites every stored notable through <see cref="JewelText.ReadableName"/>.</summary>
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
            .Select(JewelText.ReadableName)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>True when a name still carries markup — what the gate looks for.</summary>
    public static bool HasMarkup(string? name) =>
        name is not null && (name.Contains('[') || name.Contains(']') || name.Contains('|'));
}
