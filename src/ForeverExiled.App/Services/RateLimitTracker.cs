using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

namespace ForeverExiled.App.Services;

/// <summary>
/// A shared, per-policy observer for GGG's dynamic X-Rate-Limit headers. Faustus' CDN currently
/// publishes no rate-limit policy, so this is passive there; future trade sources use the same
/// tracker and obey whatever policies their responses advertise.
/// </summary>
public sealed class RateLimitTracker
{
    private readonly ConcurrentDictionary<string, PolicyState> _policies = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _waitGate = new(1, 1);
    private DateTimeOffset? _retryAfterUtc;

    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        await _waitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                DateTimeOffset? waitUntil = _retryAfterUtc;
                var now = DateTimeOffset.UtcNow;

                foreach (var state in _policies.Values)
                {
                    var candidate = state.BlockedUntil(now);
                    if (candidate is not null && (waitUntil is null || candidate.Value > waitUntil.Value))
                    {
                        waitUntil = candidate.Value;
                    }
                }

                if (waitUntil is null || waitUntil <= now)
                {
                    _retryAfterUtc = null;
                    return;
                }

                await Task.Delay(waitUntil.Value - now, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _waitGate.Release();
        }
    }

    public void Observe(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var headers = response.Headers;
        var now = DateTimeOffset.UtcNow;

        var retryAfter = ReadRetryAfter(headers.RetryAfter, now);
        if (retryAfter is not null && (response.StatusCode == HttpStatusCode.TooManyRequests || _retryAfterUtc is null))
        {
            _retryAfterUtc = retryAfter;
        }

        var all = headers.Concat(response.Content.Headers)
            .GroupBy(header => header.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.SelectMany(header => header.Value).ToArray(), StringComparer.OrdinalIgnoreCase);

        if (!TryGet(all, "X-Rate-Limit-Policy", out var policyHeaders))
        {
            // Some revisions of GGG's API document expose policy names only in the dynamic rules
            // headers. Discover them there as well, rather than hard-coding today's policy ids.
            policyHeaders = all.Keys
                .Where(key => key.StartsWith("X-Rate-Limit-Rules-", StringComparison.OrdinalIgnoreCase))
                .Select(key => key["X-Rate-Limit-Rules-".Length..])
                .ToArray();
        }

        foreach (var policy in policyHeaders.SelectMany(SplitPolicies).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rules = FindPolicyHeader(all, policy, rules: true);
            var states = FindPolicyHeader(all, policy, rules: false);
            if (rules.Length == 0)
            {
                continue;
            }

            var parsedRules = ParseTriplets(string.Join(',', rules));
            var parsedStates = ParseTriplets(string.Join(',', states));
            if (parsedRules.Count == 0)
            {
                continue;
            }

            _policies[policy] = new PolicyState(parsedRules, parsedStates, now);
        }
    }

    private static string[] FindPolicyHeader(
        IReadOnlyDictionary<string, string[]> headers,
        string policy,
        bool rules)
    {
        var suffix = rules ? "-Rules-" + policy : "-" + policy;
        var expected = "X-Rate-Limit" + suffix;
        var alternates = rules
            ? new[] { expected, "X-Rate-Limit-Rules-" + policy }
            : new[] { expected + "-State", "X-Rate-Limit-" + policy + "-State" };

        foreach (var key in alternates)
        {
            if (TryGet(headers, key, out var values))
            {
                return values;
            }
        }

        // Older responses use slash-separated names (`X-Rate-Limit-Rules/<policy>`).
        var slashKey = rules
            ? "X-Rate-Limit-Rules/" + policy
            : "X-Rate-Limit/" + policy + "-State";
        return TryGet(headers, slashKey, out var slashValues) ? slashValues : Array.Empty<string>();
    }

    private static bool TryGet(IReadOnlyDictionary<string, string[]> headers, string key, out string[] values)
    {
        if (headers.TryGetValue(key, out values!))
        {
            return true;
        }

        var found = headers.FirstOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase));
        values = found.Value ?? Array.Empty<string>();
        return found.Key is not null;
    }

    private static IEnumerable<string> SplitPolicies(string value) =>
        value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static DateTimeOffset? ReadRetryAfter(RetryConditionHeaderValue? value, DateTimeOffset now)
    {
        if (value?.Date is DateTimeOffset date)
        {
            return date > now ? date : null;
        }

        return value?.Delta is TimeSpan delta && delta > TimeSpan.Zero ? now + delta : null;
    }

    private static List<RateLimitTriple> ParseTriplets(string text)
    {
        var result = new List<RateLimitTriple>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var values = part.Split(':', StringSplitOptions.TrimEntries);
            if (values.Length < 2 ||
                !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ||
                !int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var period))
            {
                continue;
            }

            var penalty = values.Length > 2 && int.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPenalty)
                ? parsedPenalty
                : 0;
            result.Add(new RateLimitTriple(Math.Max(0, count), Math.Max(0, period), Math.Max(0, penalty)));
        }

        return result;
    }

    private sealed record RateLimitTriple(int Count, int PeriodSeconds, int PenaltySeconds);

    private sealed record PolicyState(
        IReadOnlyList<RateLimitTriple> Rules,
        IReadOnlyList<RateLimitTriple> States,
        DateTimeOffset ObservedAt)
    {
        public DateTimeOffset? BlockedUntil(DateTimeOffset now)
        {
            DateTimeOffset? blockedUntil = null;
            for (var i = 0; i < Math.Min(Rules.Count, States.Count); i++)
            {
                var rule = Rules[i];
                var state = States[i];
                // Leave one request of headroom under each advertised window. The tracker does not
                // invent capacity when rules are missing; it learns each window from a response.
                if (rule.Count > 0 && state.Count >= rule.Count - 1 && rule.PeriodSeconds > 0)
                {
                    var end = ObservedAt.AddSeconds(rule.PeriodSeconds);
                    if (end > now && (blockedUntil is null || end > blockedUntil))
                    {
                        blockedUntil = end;
                    }
                }

                if (state.PenaltySeconds > 0)
                {
                    var end = ObservedAt.AddSeconds(state.PenaltySeconds);
                    if (end > now && (blockedUntil is null || end > blockedUntil))
                    {
                        blockedUntil = end;
                    }
                }
            }

            return blockedUntil;
        }
    }
}
