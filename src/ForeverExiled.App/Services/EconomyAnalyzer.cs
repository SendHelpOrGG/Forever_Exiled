using System.Globalization;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

/// <summary>Pure local pricing and flip analysis; contains no HTTP or filesystem code.</summary>
public static class EconomyAnalyzer
{
    private sealed record DirectedRate(string From, string To, double Rate, double Volume, string MarketKey);

    private sealed record FlipObservation(double Margin, double Volume, string Route = "");

    private sealed record HourlyValue(
        CurrencyExchangeDigest Digest,
        Dictionary<string, double> ChaosPrices,
        Dictionary<string, double> ItemVolumes,
        double DivineInChaos);

    public static EconomySnapshot RefreshImageUris(EconomySnapshot snapshot, CurrencyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(catalog);

        var markets = snapshot.Markets.Select(point =>
        {
            var item = catalog.Resolve(point.Metadata);
            var marketImage = string.IsNullOrWhiteSpace(item.Image) ? point.Image : item.Image;
            return point with { Image = MakeImageUri(marketImage, point.Metadata, point.Name, point.Category) };
        }).ToArray();
        var cardFlips = snapshot.DivinationCardFlips.Select(flip =>
        {
            var cardItem = catalog.Resolve(flip.Metadata);
            var cardImage = string.IsNullOrWhiteSpace(cardItem.Image) ? flip.Image : cardItem.Image;
            return flip with { Image = MakeImageUri(cardImage, flip.Metadata, flip.Name, "Divination Cards") };
        }).ToArray();

        return new EconomySnapshot
        {
            League = snapshot.League,
            LeagueName = snapshot.LeagueName,
            HistoryHours = snapshot.HistoryHours,
            LatestHour = snapshot.LatestHour,
            FetchedAt = snapshot.FetchedAt,
            NextRefreshAt = snapshot.NextRefreshAt,
            DivineInChaos = snapshot.DivineInChaos,
            Markets = markets,
            DivinationCardFlips = cardFlips,
            CrossPairFlips = snapshot.CrossPairFlips,
            SpreadFlips = snapshot.SpreadFlips,
            Status = snapshot.Status,
        };
    }

    public static EconomySnapshot BuildSnapshot(
        IReadOnlyCollection<CurrencyExchangeDigest> history,
        CurrencyCatalog catalog,
        string league,
        int historyHours,
        DateTimeOffset? nextRefreshAt,
        string status)
    {
        var take = Math.Clamp(historyHours, 24, 168);
        var selected = history
            .Where(digest => digest.Hour > 0 && digest.Markets.Any(market => LeagueEquals(market.League, league)))
            .OrderBy(digest => digest.Hour)
            .TakeLast(take)
            .ToArray();

        if (selected.Length == 0)
        {
            return new EconomySnapshot
            {
                League = league,
                LeagueName = catalog.Leagues.FirstOrDefault(item => LeagueEquals(item.Id, league))?.Name ?? league,
                HistoryHours = take,
                NextRefreshAt = nextRefreshAt,
                Status = status,
            };
        }

        var hourly = selected.Select(digest => BuildHourly(digest, catalog, league)).ToArray();
        var latest = hourly[^1];
        // Build the Market universe from the digest's traded pairs, not only from nodes reachable
        // from Chaos. A stackable item can have real Faustus volume without a conversion path; keep
        // the row visible and mark its price unavailable rather than silently dropping it.
        var allMetadata = selected
            .SelectMany(digest => digest.Markets
                .Where(market => LeagueEquals(market.League, league) && (market.VolumeA > 0 || market.VolumeB > 0))
                .SelectMany(market => new[] { market.ItemA, market.ItemB }))
            .Where(metadata => !string.IsNullOrWhiteSpace(metadata))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var records = new List<EconomyPricePoint>(allMetadata.Length);

        foreach (var metadata in allMetadata)
        {
            var validValues = hourly
                .Where(item => item.ChaosPrices.TryGetValue(metadata, out var value) && value > 0 && double.IsFinite(value))
                .Select(item => (item.Digest.Hour, Price: item.ChaosPrices[metadata]))
                .ToArray();
            var hasPriceHistory = validValues.Length > 0;
            var current = hasPriceHistory && latest.ChaosPrices.TryGetValue(metadata, out _) &&
                          latest.ItemVolumes.TryGetValue(metadata, out var latestVolume) && latestVolume > 0;
            var lastKnown = hasPriceHistory ? validValues[^1].Price : 0;
            var item = catalog.Resolve(metadata);
            var price = Median(validValues.Select(value => value.Price));
            var startPrice = hasPriceHistory ? validValues[0].Price : 0;
            var change = startPrice > 0 ? (lastKnown - startPrice) / startPrice * 100 : 0;
            var sparkline = new List<double>(hourly.Length);
            var previous = 0d;
            foreach (var point in hourly)
            {
                if (point.ChaosPrices.TryGetValue(metadata, out var value) && value > 0 && double.IsFinite(value))
                {
                    previous = value;
                }

                sparkline.Add(previous);
            }

            latest.ItemVolumes.TryGetValue(metadata, out var volume);
            var chaosPerDivine = latest.DivineInChaos;
            var divine = chaosPerDivine > 0 ? price / chaosPerDivine : 0;
            records.Add(new EconomyPricePoint(
                metadata,
                item.Name,
                MakeImageUri(item.Image, metadata, item.Name, item.Category),
                item.Category,
                price,
                divine,
                current ? volume : 0,
                sparkline,
                change,
                NeedsTradeSearch: false,
                IsTradedInLatestHour: current)
            {
                HasPriceHistory = hasPriceHistory,
            });
        }

        var divCards = BuildCardFlips(latest, catalog);
        var crossPair = BuildCrossPairFlips(selected, hourly, catalog, league);
        var spread = BuildSpreadFlips(selected, hourly, catalog, league);
        var latestFetchedAt = selected[^1].FetchedAt;
        var leagueName = catalog.Leagues.FirstOrDefault(item => LeagueEquals(item.Id, league))?.Name ?? league;

        return new EconomySnapshot
        {
            League = league,
            LeagueName = leagueName,
            HistoryHours = take,
            LatestHour = selected[^1].Hour,
            FetchedAt = latestFetchedAt,
            NextRefreshAt = nextRefreshAt,
            DivineInChaos = latest.DivineInChaos,
            Markets = records.OrderBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            DivinationCardFlips = divCards,
            CrossPairFlips = crossPair,
            SpreadFlips = spread,
            Status = status,
        };
    }

    private static double Median(IEnumerable<double> source)
    {
        var values = source.Where(value => value > 0 && double.IsFinite(value)).OrderBy(value => value).ToArray();
        if (values.Length == 0) return 0;
        var middle = values.Length / 2;
        return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }

    private static HourlyValue BuildHourly(CurrencyExchangeDigest digest, CurrencyCatalog catalog, string league)
    {
        var markets = digest.Markets.Where(market => LeagueEquals(market.League, league)).ToArray();
        var rates = new List<DirectedRate>(markets.Length * 2);
        foreach (var market in markets)
        {
            // Prices come only from observed closed-hour volume. The low/high order-book range is
            // useful for flip detection, but it is not evidence that this item traded this hour.
            if (market.VolumeA <= 0 || market.VolumeB <= 0)
            {
                continue;
            }

            var rate = market.VolumeB / market.VolumeA;
            if (!double.IsFinite(rate) || rate <= 0)
            {
                continue;
            }

            var key = market.ItemA + "|" + market.ItemB;
            var volume = Math.Min(market.VolumeA, market.VolumeB);
            rates.Add(new DirectedRate(market.ItemA, market.ItemB, rate, volume, key));
            rates.Add(new DirectedRate(market.ItemB, market.ItemA, 1 / rate, volume, key));
        }

        var adjacency = rates.GroupBy(edge => edge.From, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key,
                group => group.OrderByDescending(edge => edge.Volume).ThenBy(edge => edge.To, StringComparer.OrdinalIgnoreCase).ToArray(),
                StringComparer.OrdinalIgnoreCase);

        var chaosNode = FindChaosNode(markets, catalog);
        var unitsPerChaos = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (chaosNode.Length > 0)
        {
            unitsPerChaos[chaosNode] = 1;
            var queue = new Queue<string>();
            queue.Enqueue(chaosNode);
            while (queue.Count > 0)
            {
                var from = queue.Dequeue();
                if (!adjacency.TryGetValue(from, out var edges))
                {
                    continue;
                }

                foreach (var edge in edges)
                {
                    if (unitsPerChaos.ContainsKey(edge.To))
                    {
                        continue;
                    }

                    var converted = unitsPerChaos[from] * edge.Rate;
                    if (!double.IsFinite(converted) || converted <= 0)
                    {
                        continue;
                    }

                    unitsPerChaos[edge.To] = converted;
                    queue.Enqueue(edge.To);
                }
            }
        }

        var chaosPrices = unitsPerChaos
            .Where(pair => pair.Value > 0 && double.IsFinite(pair.Value))
            .ToDictionary(pair => pair.Key, pair => 1 / pair.Value, StringComparer.OrdinalIgnoreCase);
        if (chaosNode.Length > 0)
        {
            chaosPrices[chaosNode] = 1;
        }

        var volumes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var market in markets)
        {
            if (chaosPrices.TryGetValue(market.ItemA, out var priceA) && market.VolumeA > 0)
            {
                AddVolume(volumes, market.ItemA, market.VolumeA * priceA);
            }
            if (chaosPrices.TryGetValue(market.ItemB, out var priceB) && market.VolumeB > 0)
            {
                AddVolume(volumes, market.ItemB, market.VolumeB * priceB);
            }
        }

        // The hub item belongs in the Market list even if the current digest has no direct trade for it.
        if (chaosNode.Length > 0)
        {
            chaosPrices.TryAdd(chaosNode, 1);
        }

        var divineNode = FindNodeByName(chaosPrices.Keys, catalog, "Divine Orb");
        var divineInChaos = divineNode.Length > 0 && chaosPrices.TryGetValue(divineNode, out var divinePrice)
            ? divinePrice
            : 0;
        return new HourlyValue(digest, chaosPrices, volumes, divineInChaos);
    }

    private static string FindChaosNode(IEnumerable<CurrencyExchangeMarket> markets, CurrencyCatalog catalog)
    {
        foreach (var id in markets.SelectMany(market => new[] { market.ItemA, market.ItemB }).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var item = catalog.Resolve(id);
            if (item.Name.Equals("Chaos Orb", StringComparison.OrdinalIgnoreCase) ||
                id.EndsWith("CurrencyRerollRare", StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }

        return string.Empty;
    }

    private static string FindNodeByName(IEnumerable<string> nodes, CurrencyCatalog catalog, string name) =>
        nodes.FirstOrDefault(id => catalog.Resolve(id).Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

    private static IReadOnlyList<EconomyDivinationCardFlip> BuildCardFlips(HourlyValue latest, CurrencyCatalog catalog)
    {
        var cards = catalog.Items.Where(item => item.Category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase))
            .GroupBy(item => item.Metadata, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var results = new List<EconomyDivinationCardFlip>();
        foreach (var card in cards)
        {
            var resolvedCard = card;
            var reward = resolvedCard.Reward.Length > 0 ? resolvedCard.Reward : "Reward not mapped";
            var rewardCategory = resolvedCard.RewardCategory.Length > 0 ? resolvedCard.RewardCategory : "Other";
            if (!latest.ChaosPrices.TryGetValue(resolvedCard.Metadata, out var cardChaos) || cardChaos <= 0)
            {
                // Metadata aliases can differ in their prefix; resolve once by the catalog label.
                var match = latest.ChaosPrices.FirstOrDefault(pair =>
                    catalog.Resolve(pair.Key).Name.Equals(resolvedCard.Name, StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrEmpty(match.Key))
                {
                    results.Add(new EconomyDivinationCardFlip(resolvedCard.Metadata, resolvedCard.Name, MakeImageUri(resolvedCard.Image, resolvedCard.Metadata, resolvedCard.Name, resolvedCard.Category),
                        Math.Max(0, resolvedCard.StackSize), reward, rewardCategory, 0, 0, 0, false));
                    continue;
                }
                cardChaos = match.Value;
                resolvedCard = resolvedCard with { Metadata = match.Key };
            }

            latest.ItemVolumes.TryGetValue(resolvedCard.Metadata, out var volume);
            results.Add(new EconomyDivinationCardFlip(
                resolvedCard.Metadata,
                resolvedCard.Name,
                MakeImageUri(resolvedCard.Image, resolvedCard.Metadata, resolvedCard.Name, resolvedCard.Category),
                Math.Max(0, resolvedCard.StackSize),
                reward,
                rewardCategory,
                cardChaos,
                resolvedCard.StackSize > 0 ? cardChaos * resolvedCard.StackSize : 0,
                volume,
                true));
        }

        return results.OrderByDescending(item => item.HasMarketData)
            .ThenByDescending(item => item.SetCostChaos)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IReadOnlyList<EconomyFlipOpportunity> BuildSpreadFlips(
        IReadOnlyList<CurrencyExchangeDigest> digests,
        IReadOnlyList<HourlyValue> hourly,
        CurrencyCatalog catalog,
        string league)
    {
        var observations = new Dictionary<string, List<(double Margin, double Volume)>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < digests.Count; index++)
        {
            var markets = EligibleMarkets(digests[index], league);
            var floor = VolumeFloor(markets);
            foreach (var market in markets)
            {
                var minimum = Math.Min(market.LowRateAToB, market.HighRateAToB);
                var maximum = Math.Max(market.LowRateAToB, market.HighRateAToB);
                if (minimum <= 0 || maximum / minimum > 3 || Math.Min(market.VolumeA, market.VolumeB) < floor)
                {
                    continue;
                }

                var midpoint = minimum / 2 + maximum / 2;
                var margin = midpoint > 0 ? (maximum - minimum) / midpoint * 100 : 0;
                if (!double.IsFinite(margin) || margin < 2)
                {
                    continue;
                }

                var key = market.ItemA + "|" + market.ItemB;
                if (!observations.TryGetValue(key, out var values))
                {
                    observations[key] = values = new List<(double, double)>();
                }
                values.Add((margin, ToChaosVolume(market, hourly[index].ChaosPrices)));
            }
        }

        var result = new List<EconomyFlipOpportunity>();
        foreach (var (key, values) in observations.Where(pair => pair.Value.Count >= 2))
        {
            var ids = key.Split('|', 2);
            if (ids.Length != 2) continue;
            var nameA = catalog.Resolve(ids[0]).Name;
            var nameB = catalog.Resolve(ids[1]).Name;
            result.Add(new EconomyFlipOpportunity(
                "Spread", key, nameA + " ↔ " + nameB, "Buy at the lower observed ratio · sell at the higher",
                values.Average(item => item.Margin), values.Count, values.Min(item => item.Volume),
                "Gross observed range before gold fees, from closed-hour digests. Verify the executable order book and gold fee in-game."));
        }

        return result.OrderByDescending(item => item.MarginPercent).Take(100).ToArray();
    }

    private static IReadOnlyList<EconomyFlipOpportunity> BuildCrossPairFlips(
        IReadOnlyList<CurrencyExchangeDigest> digests,
        IReadOnlyList<HourlyValue> hourly,
        CurrencyCatalog catalog,
        string league)
    {
        var observations = new Dictionary<string, List<FlipObservation>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < digests.Count; index++)
        {
            var markets = EligibleMarkets(digests[index], league);
            var floor = VolumeFloor(markets);
            var edges = new List<DirectedRate>();
            foreach (var market in markets)
            {
                var low = Math.Min(market.LowRateAToB, market.HighRateAToB);
                var high = Math.Max(market.LowRateAToB, market.HighRateAToB);
                var minVolume = Math.Min(market.VolumeA, market.VolumeB);
                if (low <= 0 || high / low > 3 || minVolume < floor)
                {
                    continue;
                }

                var key = market.ItemA + "|" + market.ItemB;
                // Worst-case conversion rates: receive the low end selling A, and pay the high end
                // when converting back from B. This intentionally suppresses attractive-looking
                // cycles that depend on the best print at both ends.
                edges.Add(new DirectedRate(market.ItemA, market.ItemB, low, minVolume, key));
                edges.Add(new DirectedRate(market.ItemB, market.ItemA, 1 / high, minVolume, key));
            }

            foreach (var cycle in FindNegativeCycles(edges, 8))
            {
                var product = cycle.Aggregate(1d, (value, edge) => value * edge.Rate);
                var margin = (product - 1) * 100;
                if (!double.IsFinite(margin) || margin < 2)
                {
                    continue;
                }

                var path = NormalizeCycle(cycle.Select(edge => edge.From).Append(cycle[0].From).ToArray());
                var key = string.Join(">", path);
                var route = string.Join(" → ", path.Select(id => catalog.Resolve(id).Name));
                var volume = cycle.Min(edge => EstimateEdgeVolume(edge, hourly[index].ChaosPrices));
                if (!observations.TryGetValue(key, out var values))
                {
                    observations[key] = values = new List<FlipObservation>();
                }
                values.Add(new FlipObservation(margin, volume, route));
            }
        }

        return observations.Where(pair => pair.Value.Count >= 2)
            .Select(pair => new EconomyFlipOpportunity(
                "Cross-Pair", pair.Key, pair.Value[0].Route, pair.Value[0].Route,
                pair.Value.Average(item => item.Margin), pair.Value.Count,
                pair.Value.Min(item => item.Volume),
                "Gross cycle margin before gold fees; uses the worse end of each hourly rate range. Confirm executable ratios and fees in-game."))
            .OrderByDescending(item => item.MarginPercent)
            .Take(100)
            .ToArray();
    }

    private static List<CurrencyExchangeMarket> EligibleMarkets(CurrencyExchangeDigest digest, string league) =>
        digest.Markets.Where(market => LeagueEquals(market.League, league) &&
                                      market.VolumeA >= 0 && market.VolumeB >= 0 &&
                                      market.LowRateAToB > 0 && market.HighRateAToB > 0)
            .ToList();

    private static double VolumeFloor(IReadOnlyList<CurrencyExchangeMarket> markets)
    {
        var values = markets.Select(market => Math.Min(market.VolumeA, market.VolumeB))
            .Where(value => value > 0 && double.IsFinite(value))
            .OrderBy(value => value).ToArray();
        if (values.Length == 0)
        {
            return 20;
        }

        var index = Math.Clamp((int)Math.Ceiling(values.Length * 0.9) - 1, 0, values.Length - 1);
        return Math.Max(20, values[index]);
    }

    private static IReadOnlyList<IReadOnlyList<DirectedRate>> FindNegativeCycles(List<DirectedRate> source, int maxCycles)
    {
        var remaining = source.ToList();
        var found = new List<IReadOnlyList<DirectedRate>>();
        for (var attempt = 0; attempt < maxCycles && remaining.Count > 0; attempt++)
        {
            var nodes = remaining.SelectMany(edge => new[] { edge.From, edge.To }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var distance = nodes.ToDictionary(node => node, _ => 0d, StringComparer.OrdinalIgnoreCase);
            var predecessor = new Dictionary<string, DirectedRate>(StringComparer.OrdinalIgnoreCase);
            string? updated = null;

            for (var pass = 0; pass < nodes.Length; pass++)
            {
                updated = null;
                foreach (var edge in remaining)
                {
                    var weight = -Math.Log(edge.Rate);
                    if (distance[edge.From] + weight < distance[edge.To] - 1e-12)
                    {
                        distance[edge.To] = distance[edge.From] + weight;
                        predecessor[edge.To] = edge;
                        updated = edge.To;
                    }
                }

                if (updated is null)
                {
                    break;
                }
            }

            if (updated is null || !predecessor.ContainsKey(updated))
            {
                break;
            }

            var cursor = updated;
            for (var step = 0; step < nodes.Length; step++)
            {
                if (!predecessor.TryGetValue(cursor, out var previous))
                {
                    cursor = string.Empty;
                    break;
                }
                cursor = previous.From;
            }

            if (cursor.Length == 0 || !predecessor.ContainsKey(cursor))
            {
                break;
            }

            var cycle = new List<DirectedRate>();
            var current = cursor;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (seen.Add(current) && predecessor.TryGetValue(current, out var edge))
            {
                cycle.Add(edge);
                current = edge.From;
                if (string.Equals(current, cursor, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }

            if (cycle.Count < 2 || !string.Equals(current, cursor, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            cycle.Reverse();
            found.Add(cycle);
            var used = cycle.Select(edge => edge.From + ">" + edge.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
            remaining.RemoveAll(edge => used.Contains(edge.From + ">" + edge.To));
        }

        return found;
    }

    private static string[] NormalizeCycle(string[] path)
    {
        if (path.Length < 2) return path;
        var open = path.Take(path.Length - 1).ToArray();
        var start = Array.FindIndex(open, item => string.Equals(item, open.OrderBy(value => value, StringComparer.OrdinalIgnoreCase).First(), StringComparison.OrdinalIgnoreCase));
        var rotated = open.Skip(start).Concat(open.Take(start)).ToArray();
        return rotated.Append(rotated[0]).ToArray();
    }

    private static double EstimateEdgeVolume(DirectedRate edge, IReadOnlyDictionary<string, double> prices) =>
        prices.TryGetValue(edge.From, out var price) ? edge.Volume * price : edge.Volume;

    private static double ToChaosVolume(CurrencyExchangeMarket market, IReadOnlyDictionary<string, double> prices)
    {
        var sideA = prices.TryGetValue(market.ItemA, out var priceA) ? market.VolumeA * priceA : 0;
        var sideB = prices.TryGetValue(market.ItemB, out var priceB) ? market.VolumeB * priceB : 0;
        return Math.Max(sideA, sideB);
    }

    private static void AddVolume(IDictionary<string, double> volumes, string id, double amount)
    {
        if (amount <= 0 || !double.IsFinite(amount)) return;
        volumes[id] = volumes.TryGetValue(id, out var current) ? current + amount : amount;
    }

    private static string MakeImageUri(string image, string metadata, string name, string category)
    {
        const string imageBaseUri = "https://web.poecdn.com/image/";
        const string generatedImageBaseUri = "https://web.poecdn.com/gen/image/";
        if (!string.IsNullOrWhiteSpace(image))
        {
            var normalizedImage = image.StartsWith("//", StringComparison.Ordinal) ? "https:" + image : image;
            if (Uri.TryCreate(normalizedImage, UriKind.Absolute, out var absolute) &&
                absolute.Scheme == Uri.UriSchemeHttps &&
                absolute.Host.Equals("web.poecdn.com", StringComparison.OrdinalIgnoreCase) &&
                (absolute.AbsolutePath.StartsWith("/image/", StringComparison.OrdinalIgnoreCase) ||
                 absolute.AbsolutePath.StartsWith("/gen/image/", StringComparison.OrdinalIgnoreCase)))
            {
                return absolute.ToString();
            }

            // Trade catalogs use root-relative /gen/image URLs as well as absolute CDN URLs.
            // Handle these before falling back to synthesized Art paths; only the trusted CDN paths
            // above are allowed, so a catalog value cannot redirect image requests to another host.
            if (!normalizedImage.Contains("://", StringComparison.Ordinal))
            {
                var path = normalizedImage.StartsWith('/') ? normalizedImage : "/" + normalizedImage;
                if (path.StartsWith("/gen/image/", StringComparison.OrdinalIgnoreCase))
                {
                    return generatedImageBaseUri + path["/gen/image/".Length..];
                }
                if (path.StartsWith("/image/", StringComparison.OrdinalIgnoreCase))
                {
                    return imageBaseUri + path["/image/".Length..];
                }
                if (path.StartsWith("/Art/", StringComparison.OrdinalIgnoreCase))
                {
                    return imageBaseUri + path[1..];
                }
            }
        }

        // Some catalog rows have no image URL. Preserve nested metadata folders for currency art
        // (for example Delve-crafting currencies) and normalize the DivinationCard type prefix.
        var metadataPath = metadata.Replace('\\', '/').Trim('/');
        var leaf = metadataPath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        const string itemMetadataRoot = "Metadata/Items/";
        const string currencyMetadataRoot = "Metadata/Items/Currency/";
        if (metadataPath.StartsWith(currencyMetadataRoot, StringComparison.OrdinalIgnoreCase))
        {
            var relativePath = metadataPath[itemMetadataRoot.Length..];
            return imageBaseUri + "Art/2DItems/" + EncodeImagePath(relativePath) + ".png?scale=1&h=1&w=1";
        }

        const string cardMetadataRoot = "Metadata/Items/DivinationCards/";
        if (metadataPath.StartsWith(cardMetadataRoot, StringComparison.OrdinalIgnoreCase))
        {
            var cardPath = metadataPath[cardMetadataRoot.Length..];
            var cardSegments = cardPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (cardSegments.Length > 0)
            {
                var cardLeaf = cardSegments[^1];
                const string cardPrefix = "DivinationCard";
                if (cardLeaf.StartsWith(cardPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    cardLeaf = cardLeaf[cardPrefix.Length..];
                }
                if (cardLeaf.Length == 0)
                {
                    cardLeaf = ToPascalCaseAssetName(name);
                }
                if (cardLeaf.Length > 0)
                {
                    cardSegments[^1] = cardLeaf;
                    return imageBaseUri + "Art/2DItems/DivinationCards/" +
                           EncodeImagePath(string.Join("/", cardSegments)) + ".png?scale=1&h=1&w=1";
                }
            }
        }

        var isCard = category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase) ||
                     metadataPath.Contains("/DivinationCards/", StringComparison.OrdinalIgnoreCase) ||
                     leaf.StartsWith("DivinationCard", StringComparison.OrdinalIgnoreCase);
        if (isCard)
        {
            const string cardPrefix = "DivinationCard";
            var cardName = leaf.StartsWith(cardPrefix, StringComparison.Ordinal)
                ? leaf[cardPrefix.Length..]
                : ToPascalCaseAssetName(name);
            if (cardName.Length == 0)
            {
                cardName = ToPascalCaseAssetName(name);
            }
            if (cardName.Length == 0)
            {
                cardName = ToPascalCaseAssetName(leaf);
            }
            if (cardName.Length > 0)
            {
                return imageBaseUri + "Art/2DItems/DivinationCards/" + Uri.EscapeDataString(cardName) + ".png?scale=1&h=1&w=1";
            }
        }

        var isCurrency = category.Equals("Currency", StringComparison.OrdinalIgnoreCase) ||
                         metadataPath.Contains("/Currency/", StringComparison.OrdinalIgnoreCase) ||
                         leaf.StartsWith("Currency", StringComparison.OrdinalIgnoreCase);
        if (isCurrency)
        {
            var currencyName = leaf.StartsWith("Currency", StringComparison.Ordinal)
                ? leaf
                : leaf.StartsWith("Currency", StringComparison.OrdinalIgnoreCase)
                    ? "Currency" + ToPascalCaseAssetName(name.Length > 0 ? name : leaf["Currency".Length..])
                    : "Currency" + ToPascalCaseAssetName(leaf.Length > 0 ? leaf : name);
            return imageBaseUri + "Art/2DItems/Currency/" + Uri.EscapeDataString(currencyName) + ".png?scale=1&h=1&w=1";
        }

        return string.Empty;
    }

    private static string EncodeImagePath(string path) =>
        string.Join("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    private static string ToPascalCaseAssetName(string value)
    {
        var cleaned = value.Replace("’s", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("'s", string.Empty, StringComparison.OrdinalIgnoreCase);
        var characters = new List<char>(cleaned.Length);
        var uppercaseNext = true;
        foreach (var character in cleaned)
        {
            if (!char.IsLetterOrDigit(character))
            {
                uppercaseNext = true;
                continue;
            }

            characters.Add(uppercaseNext ? char.ToUpperInvariant(character) : character);
            uppercaseNext = false;
        }

        return new string(characters.ToArray());
    }

    private static bool LeagueEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
