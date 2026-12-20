using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForeverExiled.App.Models;

/// <summary>
/// The app-owned local data folder: settings, run logs, diagnostics, Faustus JSON data and durable
/// Economy icon files. Build-analysis sample data remains embedded in the assembly.
/// </summary>
public sealed class AppStore
{
    private readonly string _root;

    public AppStore(string rootDirectory)
    {
        _root = rootDirectory;
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(Path.Combine(_root, "diagnostics"));
    }

    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public string Root => _root;

    public string IconCacheRoot => Path.Combine(_root, "icons");

    public string EconomyRoot => Path.Combine(_root, "economy");

    public string EconomyRawRoot => Path.Combine(EconomyRoot, "raw");

    public string EconomyPricesPath => Path.Combine(EconomyRoot, "prices.json");

    public string EconomyCatalogPath => Path.Combine(EconomyRoot, "catalog.json");

    public string EconomyStatePath => Path.Combine(EconomyRoot, "state.json");

    public EconomySnapshot? LoadEconomySnapshot()
    {
        try
        {
            return File.Exists(EconomyPricesPath)
                ? JsonSerializer.Deserialize<EconomySnapshot>(File.ReadAllText(EconomyPricesPath), JsonOptions)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void SaveEconomySnapshot(EconomySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        WriteAtomic(EconomyPricesPath, JsonSerializer.Serialize(snapshot, JsonOptions));
    }

    public EconomyCatalogDocument? LoadEconomyCatalog()
    {
        try
        {
            return File.Exists(EconomyCatalogPath)
                ? JsonSerializer.Deserialize<EconomyCatalogDocument>(File.ReadAllText(EconomyCatalogPath), JsonOptions)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void SaveEconomyCatalog(EconomyCatalogDocument catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        WriteAtomic(EconomyCatalogPath, JsonSerializer.Serialize(catalog, JsonOptions));
    }

    public EconomyState LoadEconomyState()
    {
        try
        {
            return File.Exists(EconomyStatePath)
                ? JsonSerializer.Deserialize<EconomyState>(File.ReadAllText(EconomyStatePath), JsonOptions) ?? new EconomyState()
                : new EconomyState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new EconomyState();
        }
    }

    public void SaveEconomyState(EconomyState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WriteAtomic(EconomyStatePath, JsonSerializer.Serialize(state, JsonOptions));
    }

    public DateTimeOffset? RawEconomyDigestFetchedAt(long hour)
    {
        var path = RawEconomyDigestPath(hour);
        if (!File.Exists(path)) return null;
        try
        {
            return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public byte[]? LoadRawEconomyDigest(long hour)
    {
        var path = RawEconomyDigestPath(hour);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var source = File.OpenRead(path);
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }

    public void SaveRawEconomyDigest(long hour, ReadOnlySpan<byte> json)
    {
        var path = RawEconomyDigestPath(hour);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        try
        {
            using (var output = File.Create(temporary))
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
            {
                gzip.Write(json);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public IReadOnlyList<long> ListRawEconomyHours()
    {
        if (!Directory.Exists(EconomyRawRoot))
        {
            return Array.Empty<long>();
        }

        return Directory.EnumerateFiles(EconomyRawRoot, "*.json.gz", SearchOption.TopDirectoryOnly)
            .Select(path => Path.GetFileName(path).Split('.', 2)[0])
            .Select(text => long.TryParse(text, out var hour) ? hour : 0)
            .Where(hour => hour > 0)
            .OrderBy(hour => hour)
            .ToArray();
    }

    public void PruneEconomyHours(long latestHour, int historyHours)
    {
        var oldestHour = latestHour - (Math.Max(1, historyHours) - 1) * 3600L;
        if (Directory.Exists(EconomyRawRoot))
        {
            foreach (var path in Directory.EnumerateFiles(EconomyRawRoot, "*.json.gz", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(path).Split('.', 2)[0];
                if (long.TryParse(name, out var hour) && hour < oldestHour)
                {
                    TryDelete(path);
                }
            }
        }
    }

    private string RawEconomyDigestPath(long hour) => Path.Combine(EconomyRawRoot, hour + ".json.gz");

    public AppSettings LoadSettings()
    {
        var path = Path.Combine(_root, "settings.json");
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var path = Path.Combine(_root, "settings.json");
        WriteAtomic(path, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Appends one line to a running log under the data folder. The debugger's output is where these
    /// get read, but a console that scrolls and a paste that starts halfway are how a diagnosis turns
    /// into a guess; a file has neither problem.
    /// </summary>
    public string AppendLog(string name, string line)
    {
        var folder = Path.Combine(_root, "logs");
        var path = Path.Combine(folder, Sanitize(name) + ".log");
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
            {
                File.Delete(path);
            }

            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch (IOException)
        {
            return string.Empty;
        }

        return path;
    }

    /// <summary>Where <see cref="AppendLog"/> writes, for a message that has to name it.</summary>
    public string LogFolder => Path.Combine(_root, "logs");

    /// <summary>
    /// The file <see cref="AppendLog"/> writes to for one named log, for the settings row that opens it.
    /// Named rather than guessed at the call site, so the button and the writer cannot drift apart.
    /// </summary>
    public string LogFile(string name) => Path.Combine(LogFolder, Sanitize(name) + ".log");

    /// <summary>
    /// Ends the run's log when the window closes, so the next launch starts with an empty one. The run
    /// that just ended is kept beside it as <c>previous.log</c>: a log that spans every launch turns
    /// "which run said that" into a question about timestamps, and a log thrown away on exit is one
    /// the reader cannot consult after closing the window to read it.
    /// </summary>
    public void RollLogs()
    {
        try
        {
            if (!Directory.Exists(LogFolder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(LogFolder, "*.log"))
            {
                if (file.EndsWith(".previous.log", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    if (new FileInfo(file).Length > 0)
                    {
                        File.Copy(file, Path.ChangeExtension(file, ".previous.log"), overwrite: true);
                    }

                    // truncate instead of delete: a delete leaves the path gone until the next line is
                    // written, and the settings row points at that path
                    using var stream = new FileStream(file, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite);
                }
                catch (IOException)
                {
                    // a file another process holds open is not worth failing a shutdown over
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// A text report for a failure a screenshot cannot explain. Kept because the next data source will
    /// need somewhere to say what it was given, and a row in the settings opens the folder.
    /// </summary>
    public string SaveDiagnosticText(string name, string text)
    {
        var safeName = Sanitize(name);
        var path = Path.Combine(_root, "diagnostics", $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{safeName}.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        catch (IOException)
        {
            return string.Empty;
        }

        return path;
    }

    public long GetCacheSizeBytes()
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch (IOException)
            {
                // ignore unreadable entries
            }
        }

        return total;
    }

    /// <summary>
    /// Empties everything the app wrote: logs included, because "free up the folder" is the row's
    /// promise and there is no cached league left for that sentence to be about instead.
    /// </summary>
    public void ClearCache()
    {
        // Preferences are not cache: clearing downloaded data must not silently reset the user's
        // league, contact or theme. Remove economy payloads, cached icons, diagnostics and logs.
        foreach (var folder in new[] { Path.Combine(_root, "diagnostics"), Path.Combine(_root, "logs"), EconomyRoot, IconCacheRoot })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                TryDelete(file);
            }
        }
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

    private static void WriteAtomic(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(c => invalid.Contains(c) ? '-' : c).ToArray();
        return new string(chars).Trim();
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
