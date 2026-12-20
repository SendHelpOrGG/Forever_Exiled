using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ForeverExiled.App.Models;
using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Services;

/// <summary>
/// A durable, URL-keyed disk cache for Economy item icons. The UI receives a StreamImageSource, but
/// the stream comes from an app-data file after the first successful download; scrolling, view
/// recycling, and later launches therefore do not ask the CDN for an already cached icon again.
/// </summary>
public sealed class IconImageCache
{
    private const int MaxIconBytes = 2 * 1024 * 1024;
    private const int CopyBufferBytes = 64 * 1024;

    private readonly HttpClient _http;
    private readonly AppStore _store;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _downloads =
        new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _maintenanceGate = new(1, 1);
    private CancellationTokenSource _cacheLifetime = new();
#if DEBUG
    private readonly ConcurrentDictionary<string, byte> _reportedDiskHits = new(StringComparer.Ordinal);
#endif
    private readonly object _coverageSync = new();
    private string?[] _marketRowIconUrls = Array.Empty<string?>();
    private string[] _marketRowLabels = Array.Empty<string>();
    private Uri[] _marketUniqueIconUris = Array.Empty<Uri>();
    private CancellationTokenSource? _coverageLogCancellation;
    private long _coverageSourceVersion;

    public IconImageCache(HttpClient http, AppStore store)
    {
        _http = http;
        _store = store;
    }

    /// <summary>Tracks URL coverage for the current Market snapshot.</summary>
    public void TrackMarketCoverage(IReadOnlyList<EconomyPricePoint> marketRows)
    {
        ArgumentNullException.ThrowIfNull(marketRows);
        var rows = marketRows.ToArray();
        long version;
        lock (_coverageSync) version = ++_coverageSourceVersion;

        _ = Task.Run(() =>
        {
            var rowUrls = rows.Select(row => TryGetTrustedIconUri(row.Image)?.AbsoluteUri).ToArray();
            var rowLabels = rows.Select(row =>
            {
                var name = string.IsNullOrWhiteSpace(row.Name) ? row.Metadata : row.Name;
                if (string.IsNullOrWhiteSpace(name)) return "Unnamed Market row";
                return string.IsNullOrWhiteSpace(row.Category) ? name : $"{name} · {row.Category}";
            }).ToArray();
            var uniqueUris = rowUrls
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Distinct(StringComparer.Ordinal)
                .Select(url => new Uri(url!, UriKind.Absolute))
                .ToArray();

            lock (_coverageSync)
            {
                if (version != _coverageSourceVersion) return;
                _marketRowIconUrls = rowUrls;
                _marketRowLabels = rowLabels;
                _marketUniqueIconUris = uniqueUris;
            }

            ScheduleMarketCoverageLog();
        });
    }

    public event Action<EconomyIconCoverage>? MarketCoverageChanged;

    /// <summary>Creates a stream-backed image source that serves trusted CDN icons from disk.</summary>
    public ImageSource? CreateImageSource(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!IsTrustedIconUri(uri))
        {
            return null;
        }

        return new StreamImageSource
        {
            Stream = cancellationToken => OpenReadAsync(uri, cancellationToken),
        };
    }

    /// <summary>
    /// Clears the app cache as one operation. The gate prevents a still-running icon download from
    /// recreating a file after the Settings cache-clear action has finished.
    /// </summary>
    public async Task ClearAppCacheAsync(Action clearAppCache, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clearAppCache);
        await _maintenanceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var oldLifetime = _cacheLifetime;
        try
        {
            oldLifetime.Cancel();
            var pending = _downloads.Values.Select(download => download.Task).ToArray();
            if (pending.Length > 0)
            {
                try
                {
                    await Task.WhenAll(pending).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // An icon request may have failed or been canceled as part of clearing. The
                    // waiting Image receives an empty stream; the rest of the app cache can clear.
                }
            }

            _downloads.Clear();
            var cachedFiles = CountCachedIcons();
            clearAppCache();
            ScheduleMarketCoverageLog();
            LogCacheCleared(cachedFiles);
        }
        finally
        {
            _cacheLifetime = new CancellationTokenSource();
            oldLifetime.Dispose();
            _maintenanceGate.Release();
        }
    }

    private async Task<Stream> OpenReadAsync(Uri uri, CancellationToken cancellationToken)
    {
        var path = CachePath(uri);
        Task<string> download;
        await _maintenanceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = TryOpenCachedFile(path);
            if (cached is not null)
            {
                LogDiskHit(uri);
                ScheduleMarketCoverageLog();
                return cached;
            }

            download = GetOrStartDownload(uri, path, _cacheLifetime.Token);
        }
        finally
        {
            _maintenanceGate.Release();
        }

        try
        {
            var readyPath = await download.WaitAsync(cancellationToken).ConfigureAwait(false);
            var readyStream = OpenCachedFile(readyPath);
            ScheduleMarketCoverageLog();
            return readyStream;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // A cache clear canceled this stream request. Do not turn a routine clear into an
            // unobserved image-task exception; future bindings will use the fresh cache generation.
            return new MemoryStream();
        }
        catch (Exception) when (download.IsFaulted)
        {
            // DownloadAndCompleteAsync logs the underlying request or file-write failure once.
            return new MemoryStream();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LogDownloadFailed(uri, ex);
            return new MemoryStream();
        }
    }

    private Task<string> GetOrStartDownload(Uri uri, string path, CancellationToken cacheToken)
    {
        var key = uri.AbsoluteUri;
        var candidate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shared = _downloads.GetOrAdd(key, candidate);
        if (ReferenceEquals(shared, candidate))
        {
            _ = DownloadAndCompleteAsync(key, uri, path, cacheToken, candidate);
        }

        return shared.Task;
    }

    private async Task DownloadAndCompleteAsync(
        string key,
        Uri uri,
        string path,
        CancellationToken cacheToken,
        TaskCompletionSource<string> completion)
    {
        try
        {
            var bytes = await DownloadToCacheAsync(uri, path, cacheToken).ConfigureAwait(false);
            LogDownloaded(uri, bytes);
            completion.TrySetResult(path);
            ScheduleMarketCoverageLog();
        }
        catch (OperationCanceledException) when (cacheToken.IsCancellationRequested)
        {
            completion.TrySetCanceled(cacheToken);
        }
        catch (Exception ex)
        {
            LogDownloadFailed(uri, ex);
            completion.TrySetException(ex);
            // A recycled Image may have canceled its WaitAsync while this shared request continued.
            // Observe the fault here as well as allowing any remaining callers to await it.
            _ = completion.Task.Exception;
        }
        finally
        {
            _downloads.TryRemove(key, out _);
        }
    }

    private async Task<long> DownloadToCacheAsync(Uri uri, string path, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_store.IconCacheRoot);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
            LogDownloadStarted(uri);
            using var response = await _http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null &&
                !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The CDN returned non-image content ({mediaType}).");
            }

            if (response.Content.Headers.ContentLength is > MaxIconBytes)
            {
                throw new InvalidDataException("The icon exceeds the 2 MiB cache limit.");
            }

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            long bytes;
            await using (var destination = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             CopyBufferBytes,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                bytes = await CopyLimitedAsync(source, destination, cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, path, overwrite: true);
            return bytes;
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private static async Task<long> CopyLimitedAsync(
        Stream source,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferBytes);
        long totalBytes = 0;
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalBytes += read;
                if (totalBytes > MaxIconBytes)
                {
                    throw new InvalidDataException("The icon exceeds the 2 MiB cache limit.");
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (totalBytes == 0)
        {
            throw new InvalidDataException("The CDN returned an empty icon.");
        }

        return totalBytes;
    }

    private static Uri? TryGetTrustedIconUri(string? imageUrl)
    {
        return Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) && IsTrustedIconUri(uri)
            ? uri
            : null;
    }

    private static bool IsTrustedIconUri(Uri uri) =>
        uri.IsAbsoluteUri &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort &&
        uri.Host.Equals("web.poecdn.com", StringComparison.OrdinalIgnoreCase) &&
        (uri.AbsolutePath.StartsWith("/image/", StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.StartsWith("/gen/image/", StringComparison.OrdinalIgnoreCase));

    private string CachePath(Uri uri)
    {
        var key = Encoding.UTF8.GetBytes(uri.AbsoluteUri);
        var hash = Convert.ToHexString(SHA256.HashData(key)).ToLowerInvariant();
        return Path.Combine(_store.IconCacheRoot, hash + ".img");
    }

    private static Stream? TryOpenCachedFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }

            if (info.Length <= 0 || info.Length > MaxIconBytes)
            {
                TryDelete(path);
                return null;
            }

            return OpenCachedFile(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Stream OpenCachedFile(string path) => new FileStream(
        path,
        FileMode.Open,
        FileAccess.Read,
        FileShare.Read | FileShare.Delete,
        CopyBufferBytes,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    private int CountCachedIcons()
    {
        try
        {
            return Directory.Exists(_store.IconCacheRoot)
                ? Directory.EnumerateFiles(_store.IconCacheRoot, "*.img", SearchOption.TopDirectoryOnly).Count()
                : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private bool IsCachedIconFile(Uri uri)
    {
        try
        {
            var info = new FileInfo(CachePath(uri));
            return info.Exists && info.Length > 0 && info.Length <= MaxIconBytes;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task LogMarketCoverageAfterIdleAsync(CancellationTokenSource debounce)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(650), debounce.Token).ConfigureAwait(false);
            string?[] rowUrls;
            string[] rowLabels;
            Uri[] uniqueUris;
            lock (_coverageSync)
            {
                rowUrls = _marketRowIconUrls;
                rowLabels = _marketRowLabels;
                uniqueUris = _marketUniqueIconUris;
            }

            var cachedUrls = new HashSet<string>(StringComparer.Ordinal);
            foreach (var uri in uniqueUris)
            {
                if (debounce.IsCancellationRequested) return;
                if (IsCachedIconFile(uri)) cachedUrls.Add(uri.AbsoluteUri);
            }

            var rowsWithIcon = rowUrls.Count(url => !string.IsNullOrWhiteSpace(url));
            var rowsCached = rowUrls.Count(url => url is not null && cachedUrls.Contains(url));
            var missingRowLabels = Enumerable.Range(0, rowUrls.Length)
                .Where(index => rowUrls[index] is { } url && !cachedUrls.Contains(url))
                .Select(index => index < rowLabels.Length && !string.IsNullOrWhiteSpace(rowLabels[index])
                    ? rowLabels[index]
                    : $"Market row {index + 1}")
                .ToArray();
            var coverage = new EconomyIconCoverage(
                rowUrls.Length,
                rowsWithIcon,
                rowsCached,
                uniqueUris.Length,
                cachedUrls.Count)
            {
                MissingRowLabels = missingRowLabels,
            };
            MarketCoverageChanged?.Invoke(coverage);
            Debug.WriteLine(
                $"[icon-cache] market-coverage marketRows={coverage.MarketRows} rowsWithIcon={coverage.RowsWithIcon} " +
                $"rowsCached={coverage.RowsCached} uniqueUrls={coverage.UniqueUrls} " +
                $"uniqueUrlsCached={coverage.UniqueUrlsCached} missingUniqueUrls={coverage.UniqueUrlsMissing}");
        }
        catch (OperationCanceledException) when (debounce.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _coverageLogCancellation, null, debounce);
            debounce.Dispose();
        }
    }

    private void ScheduleMarketCoverageLog()
    {
        var debounce = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _coverageLogCancellation, debounce);
        try
        {
            previous?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _ = LogMarketCoverageAfterIdleAsync(debounce);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Conditional("DEBUG")]
    private void LogDiskHit(Uri uri)
    {
#if DEBUG
        if (_reportedDiskHits.TryAdd(uri.AbsoluteUri, 0))
        {
            Debug.WriteLine($"[icon-cache] disk-hit uri={uri.AbsolutePath}");
        }
#endif
    }

    [Conditional("DEBUG")]
    private static void LogDownloadStarted(Uri uri) =>
        Debug.WriteLine($"[icon-cache] request-start uri={uri.AbsolutePath}");

    [Conditional("DEBUG")]
    private static void LogDownloaded(Uri uri, long bytes) =>
        Debug.WriteLine($"[icon-cache] stored bytes={bytes} uri={uri.AbsolutePath}");

    [Conditional("DEBUG")]
    private static void LogDownloadFailed(Uri uri, Exception exception) =>
        Debug.WriteLine($"[icon-cache] failed uri={uri.AbsolutePath} error={exception.GetType().Name}: {exception.Message}");

    [Conditional("DEBUG")]
    private static void LogCacheCleared(int cachedFiles) =>
        Debug.WriteLine($"[icon-cache] app cache cleared icons={cachedFiles}");
}
