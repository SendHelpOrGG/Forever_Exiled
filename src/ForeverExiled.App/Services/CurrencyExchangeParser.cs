using System.Globalization;
using System.Text.Json;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

/// <summary>Defensive parser for GGG's hourly Faustus digest response.</summary>
public static class CurrencyExchangeParser
{
    public static CurrencyExchangeDigest Parse(ReadOnlyMemory<byte> json, long expectedHour, DateTimeOffset fetchedAt)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var hour = ReadInt64(root, "id", expectedHour);
        var nextChangeId = ReadInt64(root, "next_change_id", hour + 3600);
        var markets = new List<CurrencyExchangeMarket>();

        if (TryGetProperty(root, "markets", out var marketArray) && marketArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var market in marketArray.EnumerateArray())
            {
                if (!TryParseMarket(market, out var parsed))
                {
                    continue;
                }

                markets.Add(parsed);
            }
        }

        return new CurrencyExchangeDigest(hour, nextChangeId, fetchedAt, markets);
    }

    private static bool TryParseMarket(JsonElement market, out CurrencyExchangeMarket parsed)
    {
        parsed = null!;
        var league = ReadString(market, "league");
        var pair = ReadPair(market);
        var itemA = pair.A;
        var itemB = pair.B;
        if (itemA.Length == 0 || itemB.Length == 0 || string.Equals(itemA, itemB, StringComparison.Ordinal))
        {
            return false;
        }

        var volume = GetProperty(market, "volume_traded");
        var volumeA = ReadSideNumber(volume, itemA, 0, "have", "a");
        var volumeB = ReadSideNumber(volume, itemB, 1, "want", "b");

        var lowNode = GetProperty(market, "lowest_ratio");
        var highNode = GetProperty(market, "highest_ratio");
        var low = ReadSideNumber(lowNode, itemA, 0, "have", "a");
        var high = ReadSideNumber(highNode, itemA, 0, "have", "a");
        var ratioFallback = volumeA > 0 && volumeB > 0 ? volumeB / volumeA : double.NaN;

        // GGG revisions have represented ratios both as pair-ordered numbers and as objects keyed
        // by metadata id. Normalize either orientation against the independently observed volume
        // ratio, then keep the low/high bounds in one documented direction (B per A).
        var lowRate = NormalizeRate(low, ratioFallback);
        var highRate = NormalizeRate(high, ratioFallback);
        if (!double.IsFinite(lowRate) || !double.IsFinite(highRate))
        {
            lowRate = highRate = ratioFallback;
        }

        if (double.IsFinite(lowRate) && double.IsFinite(highRate))
        {
            var lower = Math.Min(lowRate, highRate);
            var upper = Math.Max(lowRate, highRate);
            lowRate = lower;
            highRate = upper;
        }

        if (!double.IsFinite(lowRate) || lowRate <= 0)
        {
            return false;
        }

        if (!double.IsFinite(highRate) || highRate <= 0)
        {
            highRate = lowRate;
        }

        parsed = new CurrencyExchangeMarket(
            league,
            itemA,
            itemB,
            Math.Max(0, volumeA),
            Math.Max(0, volumeB),
            lowRate,
            highRate);
        return true;
    }

    private static (string A, string B) ReadPair(JsonElement market)
    {
        var pair = GetProperty(market, "market_pair");
        if (pair.ValueKind == JsonValueKind.Array)
        {
            var values = pair.EnumerateArray().Select(ReadIdentifier).Where(value => value.Length > 0).Take(2).ToArray();
            if (values.Length == 2)
            {
                return (values[0], values[1]);
            }
        }
        else if (pair.ValueKind == JsonValueKind.Object)
        {
            var first = ReadIdentifier(GetProperty(pair, "have"));
            var second = ReadIdentifier(GetProperty(pair, "want"));
            if (first.Length > 0 && second.Length > 0)
            {
                return (first, second);
            }

            var values = pair.EnumerateObject().Select(property => ReadIdentifier(property.Value))
                .Where(value => value.Length > 0).Take(2).ToArray();
            if (values.Length == 2)
            {
                return (values[0], values[1]);
            }
        }
        else if (pair.ValueKind == JsonValueKind.String)
        {
            var values = pair.GetString()?.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (values is { Length: >= 2 })
            {
                return (values[0], values[1]);
            }
        }

        var marketId = ReadString(market, "market_id");
        var marketParts = marketId.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return marketParts.Length >= 2 ? (marketParts[0], marketParts[1]) : (string.Empty, string.Empty);
    }

    private static string ReadIdentifier(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString() ?? string.Empty;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "id", "metadata", "item", "currency" })
            {
                var value = ReadString(element, key);
                if (value.Length > 0)
                {
                    return value;
                }
            }
        }

        return string.Empty;
    }

    private static double ReadSideNumber(JsonElement element, string id, int index, params string[] alternateKeys)
    {
        if (TryNumber(element, out var scalar))
        {
            return scalar;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var values = element.EnumerateArray().ToArray();
            if (index < values.Length && TryNumber(values[index], out var arrayValue))
            {
                return arrayValue;
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (TryGetProperty(element, id, out var byId) && TryNumber(byId, out var idValue))
            {
                return idValue;
            }

            foreach (var key in alternateKeys.Concat(new[] { index.ToString(CultureInfo.InvariantCulture) }))
            {
                if (TryGetProperty(element, key, out var value) && TryNumber(value, out var parsed))
                {
                    return parsed;
                }
            }
        }

        return double.NaN;
    }

    private static double NormalizeRate(double value, double observedRate)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            return double.NaN;
        }

        if (!double.IsFinite(observedRate) || observedRate <= 0)
        {
            return value;
        }

        var directDistance = Math.Abs(Math.Log(value / observedRate));
        var inverseDistance = Math.Abs(Math.Log((1 / value) / observedRate));
        return inverseDistance < directDistance ? 1 / value : value;
    }

    private static long ReadInt64(JsonElement element, string name, long fallback)
    {
        var value = GetProperty(element, name);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
            ? number
            : fallback;
    }

    private static bool TryNumber(JsonElement element, out double result)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out result))
        {
            return double.IsFinite(result);
        }

        if (element.ValueKind == JsonValueKind.String && double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            return double.IsFinite(result);
        }

        result = double.NaN;
        return false;
    }

    private static string ReadString(JsonElement element, string name)
    {
        var value = GetProperty(element, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    private static JsonElement GetProperty(JsonElement element, string name) =>
        TryGetProperty(element, name, out var value) ? value : default;

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
