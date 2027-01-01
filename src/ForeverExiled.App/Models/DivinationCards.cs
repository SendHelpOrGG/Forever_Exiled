using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForeverExiled.App.Models;

/// <summary>One divination card in the full catalog, including cards outside the default picker list.</summary>
public sealed class DivinationCardDefinition
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("stackSize")]
    public int StackSize { get; set; }

    [JsonPropertyName("reward")]
    public string Reward { get; set; } = string.Empty;

    [JsonPropertyName("rewardCategory")]
    public string RewardCategory { get; set; } = string.Empty;

    [JsonPropertyName("rewardCount")]
    public int RewardCount { get; set; } = 1;
}

/// <summary>
/// All existing Divination Cards, shipped as data (<c>Resources/divination-cards.json</c>) from
/// the game's own card definitions. The default selection is the 63-card poestash flip list;
/// a null saved selection uses that default, while an empty list means the user removed them all.
/// </summary>
public static class DivinationCards
{
    private const string ResourceName = "ForeverExiled.App.Models.Resources.divination-cards.json";

    private static readonly Lazy<CardDocument> Data = new(Load, isThreadSafe: true);

    /// <summary>Every existing card, ordered by name.</summary>
    public static IReadOnlyList<DivinationCardDefinition> All => Data.Value.Cards;

    /// <summary>Card keys in the default Divination Cards subtab list.</summary>
    public static IReadOnlyList<string> DefaultKeys => Data.Value.DefaultKeys;

    public static string MetadataFor(string key) =>
        "Metadata/Items/DivinationCards/DivinationCard" + key;

    private static CardDocument Load()
    {
        var assembly = typeof(DivinationCards).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            Debug.WriteLine($"[cards] {ResourceName} is not in the build - the card picker will be empty");
            return new CardDocument();
        }

        using var reader = new StreamReader(stream);
        try
        {
            return JsonSerializer.Deserialize<CardDocument>(reader.ReadToEnd(), Options) ?? new CardDocument();
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[cards] {ResourceName} could not be read: {ex.Message}");
            return new CardDocument();
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed class CardDocument
    {
        public List<string> DefaultKeys { get; set; } = new();
        public List<DivinationCardDefinition> Cards { get; set; } = new();
    }
}
