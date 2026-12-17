using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

public interface IEconomySource
{
    Task<EconomyFetchResult> FetchHourAsync(long hour, CancellationToken cancellationToken);
}

public sealed record EconomyFetchResult(
    long Hour,
    HttpStatusCode StatusCode,
    CurrencyExchangeDigest? Digest,
    DateTimeOffset? ExactNextRefreshUtc,
    byte[]? RawJson = null,
    DateTimeOffset? RetryAfterUtc = null,
    string Error = "")
{
    public bool Success => Digest is not null && (int)StatusCode is >= 200 and < 300;
    public bool IsNotReady => StatusCode == HttpStatusCode.NotFound;
}

/// <summary>Public, historical-only PoE 1 PC Faustus digest source.</summary>
public sealed class CurrencyExchangeSource : IEconomySource
{
    private static readonly Uri BaseUri = new("https://web.poecdn.com/api/currency-exchange/");
    private readonly HttpClient _http;
    private readonly RateLimitTracker _rateLimiter;
    private readonly PoeUserAgent _userAgent;

    public CurrencyExchangeSource(HttpClient http, RateLimitTracker rateLimiter, PoeUserAgent userAgent)
    {
        _http = http;
        _rateLimiter = rateLimiter;
        _userAgent = userAgent;
    }

    public async Task<EconomyFetchResult> FetchHourAsync(long hour, CancellationToken cancellationToken)
    {
        if (hour <= 0 || hour % 3600 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hour), "Faustus digest ids are UTC hour boundaries.");
        }
        if (!_userAgent.HasValidContactEmail)
        {
            throw new InvalidOperationException("Enter your email in setting to get Economy data updates.");
        }

        await _rateLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var userAgentHeader = _userAgent.Header;
        if (userAgentHeader.Length == 0)
        {
            throw new InvalidOperationException("Enter your email in setting to get Economy data updates.");
        }

        var uri = new Uri(BaseUri, hour.ToString(CultureInfo.InvariantCulture));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", userAgentHeader);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        _rateLimiter.Observe(response);
        var exactNextRefresh = ReadExactNextRefresh(response.Headers, response.Content.Headers);

        var retryAfter = ReadRetryAfter(response.Headers.RetryAfter);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new EconomyFetchResult(hour, response.StatusCode, null, exactNextRefresh,
                RetryAfterUtc: retryAfter, Error: "The requested hourly digest is not available yet.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadLimitedErrorAsync(response, cancellationToken).ConfigureAwait(false);
            return new EconomyFetchResult(hour, response.StatusCode, null, exactNextRefresh,
                RetryAfterUtc: retryAfter,
                Error: $"Faustus returned {(int)response.StatusCode} {response.ReasonPhrase}: {detail}");
        }

        var json = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var digest = CurrencyExchangeParser.Parse(json, hour, DateTimeOffset.UtcNow);
            if (digest.Hour != hour)
            {
                // CDN caches should be immutable by digest id. Keep the requested id as the file key,
                // but reject a mismatched payload rather than quietly labeling one hour as another.
                throw new InvalidDataException($"Requested digest {hour}, response identified itself as {digest.Hour}.");
            }

            return new EconomyFetchResult(hour, response.StatusCode, digest, exactNextRefresh, json, retryAfter);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or FormatException)
        {
            return new EconomyFetchResult(hour, response.StatusCode, null, exactNextRefresh,
                RetryAfterUtc: retryAfter,
                Error: "Could not parse the Faustus digest: " + ex.Message);
        }
    }

    private static DateTimeOffset? ReadRetryAfter(RetryConditionHeaderValue? value)
    {
        var now = DateTimeOffset.UtcNow;
        if (value?.Date is DateTimeOffset date)
        {
            return date > now ? date : null;
        }

        return value?.Delta is TimeSpan delta && delta > TimeSpan.Zero ? now + delta : null;
    }

    private static DateTimeOffset? ReadExactNextRefresh(HttpResponseHeaders response, HttpContentHeaders content)
    {
        var headers = response.Concat(content);
        foreach (var (key, values) in headers)
        {
            if (!key.Equals("X-Next-Refresh", StringComparison.OrdinalIgnoreCase) &&
                !key.Equals("X-Next-Refresh-At", StringComparison.OrdinalIgnoreCase) &&
                !key.Equals("X-Refresh-At", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var value in values)
            {
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix))
                {
                    try
                    {
                        return unix > 10_000_000_000L
                            ? DateTimeOffset.FromUnixTimeMilliseconds(unix)
                            : DateTimeOffset.FromUnixTimeSeconds(unix);
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                    }
                }

                if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                {
                    return date.ToUniversalTime();
                }
            }
        }

        return null;
    }

    private static async Task<string> ReadLimitedErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return body.Length > 400 ? body[..400] : body;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
        {
            return string.Empty;
        }
    }
}
