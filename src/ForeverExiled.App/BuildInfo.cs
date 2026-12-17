using System.Reflection;

namespace ForeverExiled.App;

/// <summary>
/// Optional Git/build details for developer diagnostics. The user-facing version label is sourced
/// from ApplicationDisplayVersion instead, so it remains stable when Git stamping is unavailable.
/// </summary>
public static class BuildInfo
{
    /// <summary>The short Git commit, when available, for developer diagnostics.</summary>
    public static string Commit { get; } = ReadCommit();

    /// <summary>The repository's commit count when the diagnostic stamp was written.</summary>
    public static int Build => CommitStamp.Build;

    /// <summary>When the assembly was written, as a short stamp. Empty when that cannot be read.</summary>
    public static string Built { get; } = BuildTime(typeof(BuildInfo).Assembly) is { } stamp
        ? stamp.ToString("yyyy-MM-dd HH:mm")
        : string.Empty;

    private static string ReadCommit()
    {
        foreach (var attribute in typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (!string.Equals(attribute.Key, "GitHead", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(attribute.Value))
            {
                continue;
            }

            var value = attribute.Value.Trim();
            if (!string.Equals(value, "local", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return CommitStamp.Head.Length > 0 ? CommitStamp.Head : "dev";
    }

    private static DateTimeOffset? BuildTime(Assembly assembly)
    {
        try
        {
            var location = assembly.Location;
            return string.IsNullOrEmpty(location) || !File.Exists(location)
                ? null
                : File.GetLastWriteTime(location);
        }
        catch (IOException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
