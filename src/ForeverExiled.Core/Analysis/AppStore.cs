using System.Text.Json;
using System.Text.Json.Serialization;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// The one folder the app owns on this device: the settings file, the run log and the diagnostics
/// drop. It used to cache a scraped league as well; there is no fetched data to cache any more, so a
/// snapshot on disk is gone with the crawler that wrote it. What is left is the app's own paperwork.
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
        foreach (var folder in new[] { _root, Path.Combine(_root, "diagnostics"), Path.Combine(_root, "logs") })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static void WriteAtomic(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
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
