using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// Turns one item tooltip into a <see cref="WatcherEye"/>.
///
/// The jewel has no data model anywhere: poe.ninja draws it as a tile and writes its modifiers
/// into a tooltip that only exists while the pointer rests on it, which is why the reader copies
/// that text into the page and this reads it. The tooltip is shaped like every item's:
///
///   Watcher's Eye
///   Prismatic Jewel
///   --------
///   Item Level: 85
///   --------
///   (20-30)% faster start of Energy Shield Recharge while affected by Discipline
///   +40% to Critical Strike Multiplier while affected by Hatred
///   --------
///   Corrupted
///
/// so the modifiers are the lines that name an aura. That test is the whole parser's spine: every
/// modifier this jewel can carry is conditional on an aura, and nothing else in the tooltip is -
/// the name, the base, the level, the separators and the flavour line all fail it. It also means a
/// rare Prismatic Jewel (same base, no aura clauses) is read as carrying nothing rather than as a
/// Watcher's Eye, and <see cref="Parse"/> returns null for it.
/// </summary>
public static class WatcherEyeParser
{
    /// <summary>The clause every Watcher's Eye modifier ends in.</summary>
    private const string Conditional = "while affected by";

    /// <summary>
    /// The auras the jewel's modifiers are written against. A line is only a complete modifier once
    /// one of these closes it, which is what lets a tooltip that wrapped a long modifier over two
    /// rendered lines be stitched back together instead of read as two modifiers.
    /// </summary>
    private static readonly string[] Auras =
    {
        "Anger", "Clarity", "Determination", "Discipline", "Grace", "Haste", "Hatred",
        "Herald of Agony", "Herald of Ash", "Herald of Ice", "Herald of Purity", "Herald of Thunder",
        "Malevolence", "Precision", "Pride", "Purity of Elements", "Purity of Fire", "Purity of Ice",
        "Purity of Lightning", "Vitality", "Wrath", "Zealotry",
    };

    /// <summary>
    /// The three lines every Watcher's Eye carries whatever it rolls, and the only lines this screen
    /// leaves out: <c>x% increased maximum Energy Shield</c>, <c>...</c> Life and <c>...</c> Mana, with
    /// x between 4 and 6.
    ///
    /// Exactly those three. They are the jewel's implicit modifiers, so they say nothing about the
    /// build - everybody wearing the jewel has them - and pooling them into the ranking buried the
    /// aura modifiers the jewel is taken for. Every other line it prints is a rolled modifier
    /// conditional on an aura, and a line is not a resource modifier for merely mentioning life:
    /// "Regenerate 1.15% of Life per second while affected by Vitality" and "Gain 8% of Maximum Mana as
    /// Extra Maximum Energy Shield while affected by Clarity" are both modifiers a build takes the
    /// jewel for, and a phrase list that flagged every mention of life, mana or energy shield took
    /// them out of the ranking with the implicits.
    /// </summary>
    private static readonly Regex ResourceMod = new(
        @"^\s*\+?\s*\d+(?:\.\d+)?\s*%\s+increased\s+maximum\s+(?:energy\s+shield|life|mana)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex BracketToken = new(@"\[(?<token>[^\[\]]*)\]", RegexOptions.Compiled);

    private static readonly Regex RunsOfWhitespace = new(@"\s+", RegexOptions.Compiled);

    private static readonly Regex ItemLevel = new(@"Item\s+Level:\s*(?<level>\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Digits = new(@"\d+(?:\.\d+)?", RegexOptions.Compiled);

    /// <summary>True when the tooltip is a Watcher's Eye at all.</summary>
    public static bool IsWatcherEyeText(string? blockText)
    {
        if (string.IsNullOrWhiteSpace(blockText))
        {
            return false;
        }

        foreach (var line in Lines(blockText))
        {
            if (WatcherEye.IsWatcherEye(line) ||
                line.StartsWith(WatcherEye.UniqueName, StringComparison.OrdinalIgnoreCase) &&
                line.Contains(WatcherEye.BaseTypeName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads one tooltip block; null when the block is not a Watcher's Eye.</summary>
    public static WatcherEye? Parse(string? blockText)
    {
        if (!IsWatcherEyeText(blockText))
        {
            return null;
        }

        var lines = Lines(blockText);
        var eye = new WatcherEye
        {
            Corrupted = lines.Any(line => line.Equals("Corrupted", StringComparison.OrdinalIgnoreCase)),
        };

        foreach (var line in lines)
        {
            var level = ItemLevel.Match(line);
            if (level.Success &&
                int.TryParse(level.Groups["level"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemLevel))
            {
                eye.ItemLevel = itemLevel;
                break;
            }
        }

        // A modifier may be wrapped over two rendered lines: the tooltip breaks the sentence where the
        // box runs out, and innerText keeps that break. So the lines are first reduced to the ones that
        // could be modifier text at all - a sentence with a number in it, or one that names an aura -
        // because everything else in the block (the name, the base, "Item Level: 85", the separators,
        // "Corrupted", the flavour line) is a line this jewel never rolls. The reduced lines are then
        // stitched: a line that is not yet closed by an aura continues into the next one.
        var modifierLines = lines
            .Where(line => line.Contains(Conditional, StringComparison.OrdinalIgnoreCase) || line.Contains('%'))
            .ToList();

        string? current = null;

        void Commit(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            // the line has to name an aura - every modifier the jewel rolls is conditional on one, and a
            // line that closes on none is a line from something else that ended up in the block, a rare
            // jewel's affixes or a second tooltip the page left on screen - or be one of the three
            // implicits, which are the only unconditional lines a Watcher's Eye prints
            var resource =
                !text.Contains(Conditional, StringComparison.OrdinalIgnoreCase) && IsResourceMod(text);

            if (!resource && !text.Contains(Conditional, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var cleaned = Clean(text);
            if (cleaned.Length == 0)
            {
                return;
            }

            var pattern = Pattern(cleaned);
            var aura = AuraOf(cleaned);
            var mod = new WatcherMod
            {
                Text = cleaned,
                Pattern = pattern,
                Aura = aura,
                IsResource = resource || IsResourceMod(cleaned),
            };

            // the same modifier printed twice (a bug in the tooltip, or a line the harvest repeated)
            // is one modifier
            if (eye.Mods.Any(existing => string.Equals(existing.Pattern, mod.Pattern, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            eye.Mods.Add(mod);
        }

        foreach (var line in modifierLines)
        {
            if (current is null)
            {
                current = line;
                continue;
            }

            if (IsClosed(current))
            {
                Commit(current);
                current = line;
                continue;
            }

            // an implicit closes on itself: it names no aura and is never half of a sentence, so the
            // three of them are three modifiers and not one welded line
            if (IsResourceMod(current))
            {
                Commit(current);
                current = line;
                continue;
            }

            // not closed yet: the tooltip may have wrapped this modifier over two rendered lines, and
            // the next line may be its rest - but only when both halves say so. The half that is still
            // open has to end as an unfinished sentence ("... as Extra", "... while affected by Purity
            // of") and the joined text has to close on an aura. A complete stat that names no aura is a
            // stat from something else, and welding it on is how two dozen unrelated affixes became one
            // row called "#% increased Area of Effect +%# Chance to Block Spell Damage while wielding a Staff"
            var joined = current + " " + line;
            if (EndsAsFragment(current) && IsClosed(joined))
            {
                current = joined;
                continue;
            }

            Commit(current);
            current = line;
        }

        Commit(current);

        return eye;
    }

    /// <summary>
    /// True when the line is one of the three implicits - <c>x% increased maximum Energy Shield</c>,
    /// Life or Mana. The whole line has to be that sentence: a rolled modifier that mentions a maximum
    /// life or mana is a rolled modifier.
    /// </summary>
    public static bool IsResourceMod(string? text) =>
        !string.IsNullOrWhiteSpace(text) && ResourceMod.IsMatch(text);

    /// <summary>The aura the modifier is conditional on, empty when it names none.</summary>
    public static string AuraOf(string? text)
    {
        var at = (text ?? string.Empty).LastIndexOf(Conditional, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return string.Empty;
        }

        var aura = text![(at + Conditional.Length)..].Trim().TrimEnd('.', ';', ',').Trim();

        // a wrapped modifier carries its aura in the middle of a longer line: keep only the name
        foreach (var name in Auras.OrderByDescending(name => name.Length))
        {
            if (aura.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return aura;
    }

    /// <summary>
    /// The roll taken out: every number becomes <c>#</c>, so a jewel rolling 41% and one rolling 38%
    /// are one modifier in the ranking instead of forty-two rows of one each.
    /// </summary>
    public static string Pattern(string? text) =>
        RunsOfWhitespace.Replace(Digits.Replace((text ?? string.Empty).Trim(), "#"), " ").Trim();

    /// <summary>
    /// The words a sentence can be cut at. A tooltip wraps because the box ran out of width, and it
    /// runs out mid-sentence - after a preposition, a conjunction, an adjective that still wants a noun.
    /// A line that ends on one of these is a line with more to say; a line that ends on "Shocked" is a
    /// line that has said all of it.
    /// </summary>
    private static readonly string[] Continuations =
    {
        "a", "an", "the", "and", "or", "of", "to", "in", "on", "at", "by", "for", "from", "with",
        "while", "when", "as", "per", "each", "every", "extra", "your", "you", "is", "are", "be",
        "that", "this", "if", "into", "over", "than", "increased", "reduced", "more", "less",
        "additional", "maximum", "minimum", "total", "all", "any", "not", "no",
    };

    /// <summary>True when the line stops mid-sentence, which is what a tooltip wrap looks like.</summary>
    private static bool EndsAsFragment(string text)
    {
        var trimmed = text.TrimEnd(' ', '.', ',', ';', ':');
        var at = trimmed.LastIndexOf(' ');
        var last = (at < 0 ? trimmed : trimmed[(at + 1)..]).Trim().ToLowerInvariant();
        return Continuations.Contains(last, StringComparer.Ordinal);
    }

    /// <summary>True when the line already ends on an aura name.</summary>
    private static bool IsClosed(string text)
    {
        var at = text.LastIndexOf(Conditional, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return false;
        }

        var tail = text[(at + Conditional.Length)..].Trim().TrimEnd('.', ';', ',').Trim();
        return Auras.Any(name => string.Equals(tail, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The tooltip's own markup taken out: <c>[Vitality|Vitality]</c> prints as <c>Vitality</c>.</summary>
    private static string Clean(string text)
    {
        var cleaned = BracketToken.Replace(text, match =>
        {
            var parts = match.Groups["token"].Value.Split(
                '|',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts.Length > 1 ? parts[^1] : string.Empty;
        });

        cleaned = RunsOfWhitespace.Replace(cleaned, " ").Trim();

        // a leftover double space where a link token was taken out reads as a typo in the tooltip
        return cleaned.Replace(" :", ":").Replace(" ,", ",").Trim();
    }

    private static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

    /// <summary>
    /// The jewel as one readable line: its item level, how many modifiers it rolled, and each of them
    /// as the game printed it, roll and aura clause and all.
    ///
    /// The modifiers, not a count of them. "3 modifiers" is the answer to a question about a jewel
    /// only if the jewels are already known, and a census log exists to be read by somebody who has
    /// not seen the page.
    /// </summary>
    public static string Describe(WatcherEye eye)
    {
        var ranked = eye.RankedMods.ToList();
        var builder = new StringBuilder();

        builder.Append(eye.ItemName);
        if (eye.ItemLevel is int itemLevel and > 0)
        {
            builder.Append(" iLvl ").Append(itemLevel);
        }

        builder.Append(" · ").Append(ranked.Count)
            .Append(ranked.Count == 1 ? " modifier" : " modifiers");

        foreach (var mod in ranked)
        {
            builder.Append(" · ").Append(mod.Text);
        }

        if (eye.ResourceCount > 0)
        {
            builder.Append(" (+").Append(eye.ResourceCount).Append(" implicit)");
        }

        if (eye.Corrupted)
        {
            builder.Append(" · corrupted");
        }

        return builder.ToString();
    }
}
