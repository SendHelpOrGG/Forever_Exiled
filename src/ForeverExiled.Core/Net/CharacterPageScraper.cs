using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Net;

/// <summary>
/// Reads a character out of poe.ninja's own character page HTML instead of its JSON endpoint.
/// The page is server-rendered and carries the whole character as embedded JSON (Astro
/// islands), and HTML routes are cached and served far more freely than the character API -
/// which is the endpoint that rate-limits a crawl into a standstill.
/// </summary>
public static partial class CharacterPageScraper
{
    public const string ClusterJewelsSection = "Cluster Jewels";

    /// <summary>
    /// The character named by the page, or <c>null</c> when the HTML carries no item data -
    /// in which case the caller should fall back to the JSON endpoint rather than guess.
    /// </summary>
    public static CharacterSnapshot? Parse(
        string html,
        string account,
        string name,
        string mainSkill = "",
        double dps = 0)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        CharacterSnapshot? best = null;

        foreach (var blob in ExtractJsonBlobs(html))
        {
            JsonElement root;
            try
            {
                using var document = JsonDocument.Parse(blob);
                var unwrapped = AstroJson.Unwrap(document.RootElement);
                if (unwrapped is null)
                {
                    continue;
                }

                using var normalized = JsonDocument.Parse(unwrapped.ToJsonString());
                root = normalized.RootElement.Clone();
            }
            catch (JsonException)
            {
                continue;
            }

            foreach (var candidate in FindCharacterObjects(root))
            {
                var snapshot = CharacterJsonParser.Parse(candidate, account, name, mainSkill, dps);
                if (best is null || snapshot.ClusterJewels.Count > best.ClusterJewels.Count)
                {
                    best = snapshot;
                }
            }
        }

        // a page that yields the character and no jewels is an answer, not a failure: plenty of builds
        // run none, and a caller that reads silence as "unreadable" throws away the one fact the page
        // gave it. Only a page carrying nothing at all is null.
        return best is { } found
               && (found.ClusterJewels.Count > 0
                   || found.ClassName.Length > 0
                   || found.Level > 0
                   || found.Dps > 0)
            ? found
            : null;
    }

    /// <summary>
    /// Every Watcher's Eye in the tooltips the reader copied into the document.
    ///
    /// The jewel is drawn as a tile like every other item and its modifiers exist nowhere but the
    /// hover tooltip, so the same harvest that feeds <see cref="ParseItems"/> feeds this: one page
    /// visit, both jewels. A page with no eye in it yields an empty list, which is an answer - most
    /// builds run a rare jewel or none - and is different from a page whose blocks never arrived.
    /// </summary>
    public static List<WatcherEye> ParseWatcherEyes(string html)
    {
        var eyes = new List<WatcherEye>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return eyes;
        }

        foreach (Match block in ItemBlock().Matches(html))
        {
            var text = WebUtility.HtmlDecode(block.Groups["text"].Value);
            var eye = WatcherEyeParser.Parse(text);
            if (eye is not null)
            {
                eyes.Add(eye);
            }
        }

        return eyes;
    }

    /// <summary>
    /// The version of the item walk this build writes. It is stored with every character because the
    /// question "was this page's eye looked for" is not answered by a boolean: a build whose tiles were
    /// hovered by a selector that did not recognise the eye stored "read" all the same, and that flag
    /// kept a census from ever opening the page again. Bumping this number makes every character read
    /// by an older walk look unread, which is exactly what it is. Version 3 is the walk that reads one
    /// tooltip at a time: the blocks version 2 stored can carry a second item's affixes, and those are
    /// rows on the screen that no build ever rolled. Version 4 reads the whole card: version 3 read one
    /// box of it and got the header, so its jewels were worn with no modifiers at all. Version 5 is the
    /// walk that refuses to store one: a jewel always rolls two or three modifiers, so a block with
    /// fewer is a tooltip the read missed and its page is left unread. Version 6 is the read that takes
    /// the eye out of the page's own payload when it is there, which is the same place the cluster
    /// jewels have always come from - so its pages are read without a single hover. Version 7 is the
    /// read that keeps the three implicits a jewel always prints and ranks every rolled line: version
    /// 6 dropped the implicits on the floor, so its jewels carry no record of them, and it flagged
    /// rolled modifiers that merely mentioned a maximum mana or life. Version 8 is the read that gets
    /// the text undamaged - every earlier version received its tooltips with the line breaks printed
    /// as backslash-n, so each card was one line, no line named an aura, and no jewel was ever stored.
    /// </summary>
    public const int EyeWalkVersion = 8;

    /// <summary>
    /// How many item tiles the reader hovered on this page, as the walk recorded it in the document.
    /// Zero means the page's items were never looked at - not that the build wears nothing.
    /// </summary>
    public static int ItemTilesLooked(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return 0;
        }

        var match = ItemTiles().Match(html);
        return match.Success && int.TryParse(match.Groups["tiles"].Value, out var tiles) ? tiles : 0;
    }

    [GeneratedRegex(@"data-tiles=""(?<tiles>\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ItemTiles();

    /// <summary>
    /// True when an item tooltip is a jewel's. The walk uses it to stop once the jewels have answered:
    /// the equipment behind them is not what either screen reads.
    /// </summary>
    public static bool LooksLikeJewel(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Contains(" Jewel", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the page carries item tooltip blocks at all. It is the difference between "this build
    /// wears no Watcher's Eye" and "this page's items were never read", and the eye census has to tell
    /// them apart: the first is a build counted in the denominator, the second is a page to reopen.
    /// </summary>
    public static bool HasItemBlocks(string html) =>
        !string.IsNullOrWhiteSpace(html) && ItemBlock().IsMatch(html);

    /// <summary>
    /// Reads the character out of the item tooltips the reader copied into the document. The page draws
    /// its jewels as tiles and keeps their affixes in a tooltip that only exists while the pointer rests
    /// on one, so this reads what the site drew: a jewel's name and size from the tooltip's first line,
    /// and its notables from the "1 Added Passive Skill is ..." lines inside it.
    /// </summary>
    public static CharacterSnapshot? ParseItems(
        string html,
        string account,
        string name,
        string mainSkill = "",
        double dps = 0)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var jewels = new List<ClusterJewel>();

        foreach (Match block in ItemBlock().Matches(html))
        {
            var text = WebUtility.HtmlDecode(block.Groups["text"].Value);
            var lines = text
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();

            var titleAt = lines.FindIndex(line => line.Contains("Cluster Jewel", StringComparison.OrdinalIgnoreCase));
            if (titleAt < 0)
            {
                continue;
            }

            var title = lines[titleAt];

            // the item prints its name on its own line and the base on the next one - "Dragon Ruin" then
            // "Large Cluster Jewel" - so a title that is only the base means the name is the line above it
            var itemName = TitleName(title);
            if (itemName.Length == 0 && titleAt > 0)
            {
                itemName = lines[titleAt - 1];
            }

            var jewel = new ClusterJewel
            {
                ItemName = itemName,
                BaseType = BaseOf(title),
                Size = SizeOf(title),
            };

            foreach (var line in lines)
            {
                // sockets first: "2 Added Passive Skills are Jewel Sockets" is shaped exactly like a
                // notable line, and reading it as one puts a notable called "Jewel Sockets" on every jewel
                var sockets = JewelSocketsLine().Match(line);
                if (sockets.Success)
                {
                    if (int.TryParse(sockets.Groups["count"].Value, out var socketCount))
                    {
                        jewel.JewelSockets = socketCount;
                    }

                    continue;
                }

                var notable = NotableLine().Match(line);
                if (notable.Success)
                {
                    var found = notable.Groups["name"].Value.Trim();
                    if (found.Length > 0
                        && !found.Contains("Jewel Socket", StringComparison.OrdinalIgnoreCase)
                        && !jewel.Notables.Contains(found, StringComparer.OrdinalIgnoreCase))
                    {
                        jewel.Notables.Add(found);
                    }
                }

                var passives = PassivesLine().Match(line);
                if (passives.Success && int.TryParse(passives.Groups["count"].Value, out var added))
                {
                    jewel.Passives = added;
                }
            }

            jewels.Add(jewel);
        }

        if (jewels.Count == 0)
        {
            return null;
        }

        return new CharacterSnapshot
        {
            Account = account,
            Name = name,
            MainSkill = mainSkill,
            Dps = dps,
            ClusterJewels = jewels,
        };
    }

    /// <summary>The rare name on a jewel's title line, empty for a plain base.</summary>
    private static string TitleName(string title)
    {
        var at = title.IndexOf("Cluster Jewel", StringComparison.OrdinalIgnoreCase);
        var head = at > 0 ? title[..at].Trim() : string.Empty;
        var size = SizeWord(title);
        return size.Length > 0 && head.EndsWith(size, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : head;
    }

    /// <summary>"Large Cluster Jewel", "Medium Cluster Jewel", "Small Cluster Jewel".</summary>
    private static string BaseOf(string title)
    {
        var size = SizeWord(title);
        return size.Length == 0 ? "Cluster Jewel" : size + " Cluster Jewel";
    }

    private static string SizeWord(string title)
    {
        foreach (var word in new[] { "Large", "Medium", "Small" })
        {
            if (title.Contains(word + " Cluster Jewel", StringComparison.OrdinalIgnoreCase))
            {
                return word;
            }
        }

        return string.Empty;
    }

    private static ClusterSize SizeOf(string title) => SizeWord(title) switch
    {
        "Large" => ClusterSize.Large,
        "Medium" => ClusterSize.Medium,
        "Small" => ClusterSize.Small,
        _ => ClusterSize.Unknown,
    };

    [GeneratedRegex(@"^Adds (?<count>\d+) Passive Skills?", RegexOptions.IgnoreCase)]
    private static partial Regex PassivesLine();

    [GeneratedRegex(@"<pre class=""fe-item"">(?<text>.*?)</pre>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ItemBlock();

    [GeneratedRegex(@"Added Passive Skill(?:s)? (?:is|are) (?<name>[^\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex NotableLine();

    [GeneratedRegex(@"(?<count>\d+) Added Passive Skills? (?:is|are) Jewel Sockets?", RegexOptions.IgnoreCase)]
    private static partial Regex JewelSocketsLine();

    /// <summary>
    /// What a character page is made of, in a few lines: how many scripts it carries, which of them hold a
    /// payload this app would recognise, and where the words "Cluster Jewel" actually sit. A page that
    /// renders nineteen cluster jewels and yields no model is a question about its shape, and this answers
    /// it without shipping a quarter of a megabyte of markup around.
    /// </summary>
    public static string Shape(string html)
    {
        var note = new StringBuilder();
        if (string.IsNullOrEmpty(html))
        {
            return "page was empty";
        }

        var scripts = ScriptTag().Matches(html);
        var json = 0;
        var flight = 0;
        var items = 0;
        var cluster = 0;

        foreach (Match script in scripts)
        {
            var attributes = script.Groups["attrs"].Value;
            var body = script.Groups["body"].Value;

            if (attributes.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                json++;
            }

            if (body.Contains("__next_f", StringComparison.Ordinal) || body.Contains("self.__next", StringComparison.Ordinal))
            {
                flight++;
            }

            if (body.Contains("items", StringComparison.OrdinalIgnoreCase))
            {
                items++;
            }

            if (body.Contains("Cluster Jewel", StringComparison.OrdinalIgnoreCase))
            {
                cluster++;
            }
        }

        note.AppendLine(
            $"scripts {scripts.Count}: application/json {json}, next-flight {flight}, mention items {items}, " +
            $"mention cluster {cluster}");

        note.AppendLine(
            $"markers: astro-island {Count(html, "astro-island")}, __NEXT_DATA__ {Count(html, "__NEXT_DATA__")}, " +
            $"data-tooltip {Count(html, "data-tooltip")}, itemprop {Count(html, "itemprop")}, " +
            $"data-item {Count(html, "data-item")}");

        var at = 0;
        var shown = 0;
        while (shown < 3 && (at = html.IndexOf("Cluster Jewel", at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var from = Math.Max(0, at - 220);
            var to = Math.Min(html.Length, at + 260);
            note.AppendLine($"  near: {Squash(html[from..to])}");
            at += 13;
            shown++;
        }

        return note.ToString();
    }

    private static string Squash(string text) =>
        Regex.Replace(text.Replace('\n', ' ').Replace('\r', ' '), @"\s+", " ").Trim();

    private static int Count(string text, string needle)
    {
        var count = 0;
        var at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            count++;
            at += needle.Length;
        }

        return count;
    }

    [GeneratedRegex(@"<script\b(?<attrs>[^>]*)>(?<body>.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

    /// <summary>The page the site itself links each ladder row to.</summary>
    public static string PagePath(string leagueSlug, string account, string name)
    {
        var accountSlug = account.Replace('#', '-').Trim().ToLowerInvariant();
        return $"poe1/builds/{leagueSlug}/character/{Uri.EscapeDataString(accountSlug)}/{Uri.EscapeDataString(name)}";
    }

    /// <summary>
    /// Every JSON payload a server-rendered page can hide a model in: a JSON script block, or
    /// an Astro island's escaped <c>props</c> attribute.
    /// </summary>
    internal static IEnumerable<string> ExtractJsonBlobs(string html)
    {
        foreach (Match match in JsonScript().Matches(html))
        {
            var text = match.Groups["json"].Value.Trim();
            if (text.Length > 1)
            {
                yield return text;
            }
        }

        foreach (Match match in PropsAttribute().Matches(html))
        {
            var text = WebUtility.HtmlDecode(match.Groups["json"].Value).Trim();
            if (text.Length > 1 && (text[0] == '{' || text[0] == '['))
            {
                yield return text;
            }
        }
    }

    /// <summary>Objects anywhere in the tree that could be a character with its items.</summary>
    internal static IEnumerable<JsonElement> FindCharacterObjects(JsonElement element)
    {
        var queue = new Queue<JsonElement>();
        queue.Enqueue(element);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            if (current.ValueKind == JsonValueKind.Object)
            {
                var looksLikeCharacter = current.TryGetProperty("clusterJewels", out _)
                                         || current.TryGetProperty("items", out _)
                                         || current.TryGetProperty("equipment", out _)
                                         || current.TryGetProperty("jewels", out _);

                if (looksLikeCharacter)
                {
                    yield return current;
                }

                foreach (var property in current.EnumerateObject())
                {
                    if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        queue.Enqueue(property.Value);
                    }
                }
            }
            else if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in current.EnumerateArray())
                {
                    if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        queue.Enqueue(item);
                    }
                }
            }
        }
    }

    [GeneratedRegex(@"<script[^>]*type\s*=\s*[""']application/json[""'][^>]*>(?<json>.*?)</script>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex JsonScript();

    // Astro writes island props as an HTML-escaped JSON attribute
    [GeneratedRegex(@"props\s*=\s*""(?<json>[^""]*)""", RegexOptions.Singleline)]
    private static partial Regex PropsAttribute();
}

/// <summary>
/// Astro serialises island props as <c>[tag, value]</c> pairs - 0 for a value, 1 for a
/// container whose entries are <c>["key", [tag, value]]</c> pairs or plain wrapped values.
/// The same tagging shows up in poe.ninja's own JSON, so unwrapping is worth having once.
/// </summary>
internal static class AstroJson
{
    public static JsonNode? Unwrap(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => UnwrapObject(element),
        JsonValueKind.Array => UnwrapArray(element),
        JsonValueKind.String => JsonValue.Create(element.GetString()),
        JsonValueKind.Number => element.TryGetInt64(out var whole)
            ? JsonValue.Create(whole)
            : JsonValue.Create(element.GetDouble()),
        JsonValueKind.True => JsonValue.Create(true),
        JsonValueKind.False => JsonValue.Create(false),
        _ => null,
    };

    private static JsonObject UnwrapObject(JsonElement element)
    {
        var result = new JsonObject();
        foreach (var property in element.EnumerateObject())
        {
            result[property.Name] = Unwrap(property.Value);
        }

        return result;
    }

    private static JsonNode? UnwrapArray(JsonElement element)
    {
        if (IsTagged(element, out var tag))
        {
            return tag == 0 ? Unwrap(element[1]) : UnwrapContainer(element[1]);
        }

        var array = new JsonArray();
        foreach (var item in element.EnumerateArray())
        {
            array.Add(Unwrap(item));
        }

        return array;
    }

    private static JsonNode? UnwrapContainer(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return Unwrap(value);
        }

        var entries = value.EnumerateArray().ToList();
        var isDictionary = entries.Count > 0 && entries.All(entry =>
            entry.ValueKind == JsonValueKind.Array &&
            entry.GetArrayLength() == 2 &&
            entry[0].ValueKind == JsonValueKind.String);

        if (!isDictionary)
        {
            var array = new JsonArray();
            foreach (var entry in entries)
            {
                array.Add(Unwrap(entry));
            }

            return array;
        }

        var result = new JsonObject();
        foreach (var entry in entries)
        {
            result[entry[0].GetString()!] = Unwrap(entry[1]);
        }

        return result;
    }

    private static bool IsTagged(JsonElement element, out int tag)
    {
        tag = -1;
        return element.ValueKind == JsonValueKind.Array &&
               element.GetArrayLength() == 2 &&
               element[0].ValueKind == JsonValueKind.Number &&
               element[0].TryGetInt32(out tag) &&
               tag is 0 or 1;
    }
}
