using System.Globalization;
using System.Text.Json;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

/// <summary>
/// Cached names/icons/categories for metadata ids in the exchange feed, plus the public league list.
/// The trade-data endpoints are downloaded once and retained; they provide labels, not prices.
/// </summary>
public sealed class CurrencyCatalog
{
    private static readonly Uri StaticUri = new("https://www.pathofexile.com/api/trade/data/static");
    private static readonly Uri ItemsUri = new("https://www.pathofexile.com/api/trade/data/items");
    private static readonly Uri LeaguesUri = new("https://api.pathofexile.com/leagues?type=main&limit=50");
    private static readonly TimeSpan RefreshAge = TimeSpan.FromDays(7);

    private readonly HttpClient _http;
    private readonly AppStore _store;
    private readonly RateLimitTracker _rateLimiter;
    private readonly PoeUserAgent _userAgent;
    private readonly object _gate = new();
    private EconomyCatalogDocument? _document;
    private Dictionary<string, EconomyCatalogItem>? _byAlias;

    public CurrencyCatalog(HttpClient http, AppStore store, RateLimitTracker rateLimiter, PoeUserAgent userAgent)
    {
        _http = http;
        _store = store;
        _rateLimiter = rateLimiter;
        _userAgent = userAgent;
    }

    public IReadOnlyList<EconomyLeague> Leagues => EnsureDocument().Leagues;

    public IReadOnlyList<EconomyCatalogItem> Items => EnsureDocument().Items;

    public async Task<EconomyCatalogDocument> LoadAsync(CancellationToken cancellationToken)
    {
        var cached = _store.LoadEconomyCatalog();
        if (cached is not null)
        {
            SetDocument(MergeSeeds(cached));
        }

        if (!_userAgent.HasValidContactEmail)
        {
            var localOnly = MergeSeeds(cached ?? new EconomyCatalogDocument { UpdatedAt = DateTimeOffset.MinValue });
            SetDocument(localOnly);
            return localOnly;
        }

        // The static item mapping changes infrequently, but `category.current` on the public league
        // list is session-sensitive. Refresh leagues once per app session even when the item catalog
        // is still fresh, so the default softcore league does not linger into a new league launch.
        var cacheFresh = cached is not null && DateTimeOffset.UtcNow - cached.UpdatedAt < RefreshAge;
        var document = new EconomyCatalogDocument
        {
            UpdatedAt = cached?.UpdatedAt ?? DateTimeOffset.MinValue,
            Items = cached?.Items?.ToList() ?? SeedItems().ToList(),
            Leagues = cached?.Leagues ?? new List<EconomyLeague>(),
        };

        // Download sequentially: a policy header from one response must be observed before the
        // next request is sent. Parallel startup requests would all pass an empty tracker at once.
        byte[]? staticJson = null;
        byte[]? itemJson = null;
        byte[]? leaguesJson = null;
        if (!cacheFresh)
        {
            staticJson = await TryDownloadJsonAsync(StaticUri, cancellationToken).ConfigureAwait(false);
            itemJson = await TryDownloadJsonAsync(ItemsUri, cancellationToken).ConfigureAwait(false);
        }
        leaguesJson = await TryDownloadJsonAsync(LeaguesUri, cancellationToken).ConfigureAwait(false);

        var downloadedItems = new List<EconomyCatalogItem>();
        var staticParsed = false;
        var itemsParsed = false;
        if (staticJson is not null)
        {
            try
            {
                var parsed = ParseItemCatalog(staticJson);
                downloadedItems.AddRange(parsed);
                staticParsed = parsed.Count > 0;
            }
            catch (JsonException)
            {
            }
        }
        if (itemJson is not null)
        {
            try
            {
                var parsed = ParseItemCatalog(itemJson);
                downloadedItems.AddRange(parsed);
                itemsParsed = parsed.Count > 0;
            }
            catch (JsonException)
            {
            }
        }
        if (leaguesJson is not null)
        {
            try
            {
                var leagues = ParseLeagues(leaguesJson);
                if (leagues.Count > 0)
                {
                    document.Leagues = leagues;
                }
            }
            catch (JsonException)
            {
            }
        }
        if (!cacheFresh && staticParsed && itemsParsed)
        {
            document.UpdatedAt = DateTimeOffset.UtcNow;
        }

        document.Items = MergeItems(document.Items, downloadedItems);
        document = MergeSeeds(document);
        SetDocument(document);
        try
        {
            _store.SaveEconomyCatalog(document);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only app-data folder should not prevent the cached/fallback catalog from working.
        }

        return document;
    }

    public EconomyCatalogItem Resolve(string metadata)
    {
        var key = NormalizeMetadata(metadata);
        var map = EnsureMap();
        if (map.TryGetValue(key, out var direct))
        {
            return direct with { Metadata = metadata };
        }

        // Trade catalog image names often omit the type prefix; try the basename suffix too.
        var leaf = key.StartsWith("currency", StringComparison.Ordinal) ? key[8..]
            : key.StartsWith("divinationcard", StringComparison.Ordinal) ? key[13..]
            : key;
        if (map.TryGetValue(leaf, out var byLeaf))
        {
            return byLeaf with { Metadata = metadata };
        }

        return new EconomyCatalogItem(metadata, string.Empty, HumanizeMetadata(metadata), string.Empty,
            GuessCategory(metadata));
    }

    public EconomyLeague? CurrentSoftcoreLeague()
    {
        var leagues = Leagues;
        return leagues.FirstOrDefault(league => league.IsCurrent && !IsHardcoreOrSsf(league))
            ?? leagues.FirstOrDefault(league => league.IsCurrent)
            ?? leagues.FirstOrDefault(league => league.Id.Equals("Standard", StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<EconomyLeague> VisibleLeagues(bool showPrivate)
    {
        var leagues = Leagues.Where(league => showPrivate || !league.IsPrivate)
            .OrderByDescending(league => league.IsCurrent)
            .ThenBy(league => league.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return leagues;
    }

    private async Task<byte[]?> TryDownloadJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            return await DownloadJsonAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<byte[]?> DownloadJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!_userAgent.HasValidContactEmail)
        {
            return null;
        }

        await _rateLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var userAgentHeader = _userAgent.Header;
        if (userAgentHeader.Length == 0)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", userAgentHeader);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        _rateLimiter.Observe(response);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private static List<EconomyLeague> ParseLeagues(byte[] json)
    {
        var result = new List<EconomyLeague>();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var league in root.EnumerateArray())
        {
            var id = ReadString(league, "id");
            if (id.Length == 0)
            {
                continue;
            }

            var name = ReadString(league, "text");
            if (name.Length == 0)
            {
                name = id;
            }

            var category = GetProperty(league, "category");
            var categoryId = ReadString(category, "id");
            var current = ReadBool(category, "current") || ReadBool(league, "current");
            var isPrivate = ReadBool(league, "private") || ReadBool(league, "is_private");
            result.Add(new EconomyLeague(id, name, categoryId, current, isPrivate));
        }

        return result;
    }

    private static List<EconomyCatalogItem> ParseItemCatalog(byte[] json)
    {
        var result = new List<EconomyCatalogItem>();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Visit(root, string.Empty, result);
        return result;
    }

    private static void Visit(JsonElement element, string inheritedCategory, List<EconomyCatalogItem> result)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                Visit(child, inheritedCategory, result);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var hasEntries = GetProperty(element, "entries").ValueKind == JsonValueKind.Array;
        var category = hasEntries
            ? FirstNonEmpty(ReadString(element, "label"), ReadString(element, "id"), inheritedCategory)
            : inheritedCategory;
        var name = FirstNonEmpty(ReadString(element, "text"), ReadString(element, "name"), hasEntries ? string.Empty : ReadString(element, "label"));
        var image = ReadString(element, "image");
        var id = ReadString(element, "id");
        var metadata = FirstNonEmpty(ReadString(element, "metadata"), ReadString(element, "type"));
        var stackSize = ReadInt32(element, "stackSize", 1);

        if (name.Length > 0 && (image.Length > 0 || metadata.Length > 0))
        {
            var alias = metadata.Length > 0 ? metadata : ImageBasename(image);
            if (alias.Length > 0)
            {
                result.Add(new EconomyCatalogItem(alias, id, name, image, NormalizeCategory(category), Math.Max(1, stackSize)));
            }
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                Visit(property.Value, category, result);
            }
        }
    }

    private static EconomyCatalogDocument MergeSeeds(EconomyCatalogDocument document)
    {
        var items = MergeItems(SeedItems(), document.Items ?? new List<EconomyCatalogItem>());
        return new EconomyCatalogDocument
        {
            UpdatedAt = document.UpdatedAt,
            PatchVersion = document.PatchVersion,
            Leagues = document.Leagues ?? new List<EconomyLeague>(),
            Items = items,
        };
    }

    private static List<EconomyCatalogItem> MergeItems(IEnumerable<EconomyCatalogItem> preferred, IEnumerable<EconomyCatalogItem> extra)
    {
        var result = new Dictionary<string, EconomyCatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in extra.Concat(preferred))
        {
            var alias = NormalizeMetadata(item.Metadata);
            if (alias.Length == 0)
            {
                continue;
            }

            if (!result.TryGetValue(alias, out var existing))
            {
                result[alias] = item;
                continue;
            }

            result[alias] = new EconomyCatalogItem(
                item.Metadata,
                item.TradeId.Length > 0 ? item.TradeId : existing.TradeId,
                item.Name.Length > 0 ? item.Name : existing.Name,
                item.Image.Length > 0 ? item.Image : existing.Image,
                item.Category.Length > 0 ? item.Category : existing.Category,
                item.StackSize > 1 ? item.StackSize : existing.StackSize,
                item.Reward.Length > 0 ? item.Reward : existing.Reward,
                item.RewardTradeId.Length > 0 ? item.RewardTradeId : existing.RewardTradeId,
                item.RewardCategory.Length > 0 ? item.RewardCategory : existing.RewardCategory);
        }

        return result.Values.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<EconomyCatalogItem> SeedItems()
    {
        static EconomyCatalogItem Currency(string key, string name, string tradeId, string category = "Currency") =>
            new("Metadata/Items/Currency/" + key, tradeId, name, string.Empty, category);
        static EconomyCatalogItem Card(string key, string name, int stack, string reward, string rewardCategory) =>
            new("Metadata/Items/DivinationCards/DivinationCard" + key, key.ToLowerInvariant(), name,
                string.Empty, "Divination Cards", stack, reward, string.Empty, rewardCategory);

        return new[]
        {
            Currency("CurrencyRerollMagic", "Orb of Alteration", "alt"),
            Currency("CurrencyAddModToMagic", "Orb of Augmentation", "aug"),
            Currency("CurrencyAddModToRare", "Regal Orb", "regal"),
            Currency("CurrencyRerollRare", "Chaos Orb", "chaos"),
            Currency("CurrencyUpgradeToRare", "Orb of Alchemy", "alch"),
            Currency("CurrencyRemoveMod", "Orb of Scouring", "scour"),
            Currency("CurrencyUpgradeToMagic", "Orb of Transmutation", "transmute"),
            Currency("CurrencyExaltedOrb", "Exalted Orb", "exalted"),
            Currency("CurrencyDivineOrb", "Divine Orb", "divine"),
            Currency("CurrencyMirror", "Mirror of Kalandra", "mirror"),
            Currency("CurrencyVaalOrb", "Vaal Orb", "vaal"),
            Currency("CurrencyJewellers", "Jeweller's Orb", "jew"),
            Currency("CurrencyChromatic", "Chromatic Orb", "chrom"),
            Currency("CurrencyFusing", "Orb of Fusing", "fusing"),
            Currency("CurrencyGemQuality", "Gemcutter's Prism", "gcp"),
            Currency("CurrencySimple", "Glassblower's Bauble", "bauble"),
            Currency("CurrencyInstillingOrb", "Instilling Orb", "instilling"),
            Currency("CurrencyEnkindlingOrb", "Enkindling Orb", "enkindling"),
            Currency("CurrencyStackedDeck", "Stacked Deck", "stacked-deck"),
            Currency("CurrencyRitualSplinter", "Ritual Splinter", "ritual-splinter", "Fragments"),
            Currency("CurrencyAncientOrb", "Ancient Orb", "ancient"),
            Currency("CurrencyAnnulment", "Orb of Annulment", "annul"),
            Currency("CurrencyBinding", "Orb of Binding", "binding"),
            Currency("CurrencyHorizon", "Orb of Horizons", "horizon"),
            Currency("CurrencyHarbinger", "Harbinger's Orb", "harbinger"),
            Currency("CurrencyShardMirror", "Mirror Shard", "mirror-shard"),
            Currency("CurrencyShardExalted", "Exalted Shard", "exalted-shard"),
            Currency("CurrencyShardChaos", "Chaos Shard", "chaos-shard"),
            Currency("CurrencyFossil", "Fossil", "fossil", "Fossils"),
            Currency("CurrencyResonator", "Resonator", "resonator", "Resonators"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyRerollRareEssence", "essence", "Essence", string.Empty, "Essences"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyRerollRareVeiled", "veiled-chaos", "Veiled Chaos Orb", string.Empty, "Currency"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyDeliriumOrb", "delirium-orb", "Delirium Orb", string.Empty, "Delirium Orbs"),
            Card("SuccorOfTheSinless", "Succor of the Sinless", 6, "Bottled Faith", "Unique Flask"),
            Card("ThePatient", "The Patient", 8, "The Nurse", "Divination Card"),
            Card("TheNurse", "The Nurse", 8, "The Doctor", "Divination Card"),
            Card("TheDoctor", "The Doctor", 8, "Headhunter", "Unique Belt"),
            Card("TheApothecary", "The Apothecary", 5, "Mageblood", "Unique Belt"),
            Card("HouseOfMirrors", "House of Mirrors", 9, "Mirror of Kalandra", "Currency"),
            Card("TheFortunate", "The Fortunate", 12, "Divine Orb", "Currency"),
            Card("TheSephirot", "The Sephirot", 11, "Divine Orb", "Currency"),
            Card("TheFiend", "The Fiend", 11, "Headhunter", "Unique Belt"),
            Card("Humility", "Humility", 9, "Tabula Rasa", "Unique Body Armour"),
            Card("TheDapperProdigy", "The Dapper Prodigy", 6, "Six-Link Body Armour", "Other"),
        };
    }

    private EconomyCatalogDocument EnsureDocument()
    {
        lock (_gate)
        {
            return _document ??= MergeSeeds(_store.LoadEconomyCatalog() ?? new EconomyCatalogDocument());
        }
    }

    private Dictionary<string, EconomyCatalogItem> EnsureMap()
    {
        lock (_gate)
        {
            if (_byAlias is not null)
            {
                return _byAlias;
            }

            var map = new Dictionary<string, EconomyCatalogItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in EnsureDocument().Items)
            {
                AddAlias(map, NormalizeMetadata(item.Metadata), item);
                AddAlias(map, NormalizeMetadata(item.TradeId), item);
                AddAlias(map, NormalizeMetadata(ImageBasename(item.Image)), item);
                AddAlias(map, NormalizeMetadata(item.Name), item);
            }

            _byAlias = map;
            return map;
        }
    }

    private void SetDocument(EconomyCatalogDocument document)
    {
        lock (_gate)
        {
            _document = document;
            _byAlias = null;
        }
    }

    private static void AddAlias(Dictionary<string, EconomyCatalogItem> map, string key, EconomyCatalogItem item)
    {
        if (key.Length > 0 && !map.ContainsKey(key))
        {
            map[key] = item;
        }
    }

    private static bool IsHardcoreOrSsf(EconomyLeague league) =>
        league.Id.Contains("hardcore", StringComparison.OrdinalIgnoreCase) ||
        league.Id.Contains("ssf", StringComparison.OrdinalIgnoreCase) ||
        league.Id.Contains("ruthless", StringComparison.OrdinalIgnoreCase) ||
        league.Category.Contains("hardcore", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCategory(string category)
    {
        if (category.Contains("divination", StringComparison.OrdinalIgnoreCase) || category.Contains("card", StringComparison.OrdinalIgnoreCase))
            return "Divination Cards";
        if (category.Contains("fragment", StringComparison.OrdinalIgnoreCase) || category.Contains("scarab", StringComparison.OrdinalIgnoreCase))
            return "Fragments";
        if (category.Contains("fossil", StringComparison.OrdinalIgnoreCase)) return "Fossils";
        if (category.Contains("resonator", StringComparison.OrdinalIgnoreCase)) return "Resonators";
        if (category.Contains("essence", StringComparison.OrdinalIgnoreCase)) return "Essences";
        if (category.Contains("omen", StringComparison.OrdinalIgnoreCase)) return "Omens";
        if (category.Contains("oil", StringComparison.OrdinalIgnoreCase)) return "Oils";
        if (category.Contains("scarab", StringComparison.OrdinalIgnoreCase)) return "Scarabs";
        if (category.Contains("currency", StringComparison.OrdinalIgnoreCase)) return "Currency";
        return category.Length == 0 ? "Other" : category;
    }

    private static string GuessCategory(string metadata)
    {
        var value = metadata;
        if (value.Contains("DivinationCard", StringComparison.OrdinalIgnoreCase)) return "Divination Cards";
        if (value.Contains("Fossil", StringComparison.OrdinalIgnoreCase)) return "Fossils";
        if (value.Contains("Resonator", StringComparison.OrdinalIgnoreCase)) return "Resonators";
        if (value.Contains("Essence", StringComparison.OrdinalIgnoreCase)) return "Essences";
        if (value.Contains("Scarab", StringComparison.OrdinalIgnoreCase)) return "Scarabs";
        if (value.Contains("Oil", StringComparison.OrdinalIgnoreCase)) return "Oils";
        if (value.Contains("Omen", StringComparison.OrdinalIgnoreCase)) return "Omens";
        if (value.Contains("Fragment", StringComparison.OrdinalIgnoreCase) || value.Contains("Splinter", StringComparison.OrdinalIgnoreCase)) return "Fragments";
        if (value.Contains("Currency", StringComparison.OrdinalIgnoreCase)) return "Currency";
        return "Other";
    }

    private static string HumanizeMetadata(string metadata)
    {
        var leaf = metadata.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? metadata;
        foreach (var prefix in new[] { "DivinationCard", "Currency", "Metadata" })
        {
            if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                leaf = leaf[prefix.Length..];
            }
        }

        if (leaf.Length == 0)
        {
            return "Unknown exchange item";
        }

        var chars = new List<char>(leaf.Length + 8);
        for (var i = 0; i < leaf.Length; i++)
        {
            var current = leaf[i];
            if (i > 0 && char.IsUpper(current) && (char.IsLower(leaf[i - 1]) || (i + 1 < leaf.Length && char.IsLower(leaf[i + 1]))))
            {
                chars.Add(' ');
            }
            chars.Add(current);
        }

        return new string(chars.ToArray()).Replace('_', ' ').Trim();
    }

    private static string NormalizeMetadata(string value)
    {
        var leaf = value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? value;
        leaf = leaf.ToLowerInvariant();
        if (leaf.StartsWith("divinationcard", StringComparison.Ordinal)) leaf = leaf[13..];
        if (leaf.StartsWith("currency", StringComparison.Ordinal)) leaf = leaf[8..];
        return new string(leaf.Where(char.IsLetterOrDigit).ToArray());
    }

    private static string ImageBasename(string image)
    {
        if (string.IsNullOrWhiteSpace(image)) return string.Empty;
        var path = image.Split('?', '#')[0].Replace('\\', '/');
        return Path.GetFileNameWithoutExtension(path);
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private static string ReadString(JsonElement element, string name)
    {
        var value = GetProperty(element, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    private static int ReadInt32(JsonElement element, string name, int fallback)
    {
        var value = GetProperty(element, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed) ? parsed
            : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed
            : fallback;
    }

    private static bool ReadBool(JsonElement element, string name)
    {
        var value = GetProperty(element, name);
        return value.ValueKind is JsonValueKind.True ||
               (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var result) && result);
    }

    private static JsonElement GetProperty(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
            }
        }
        return default;
    }
}
