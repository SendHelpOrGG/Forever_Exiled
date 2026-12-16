using System.Reflection;

namespace ForeverExiled.App;

/// <summary>
/// What this binary actually is, in one line. Rebuilding is the only way a change reaches the
/// running app, and "nothing changed" is impossible to distinguish from "the build did not
/// happen" without something on screen saying which build you are looking at.
/// </summary>
public static class BuildInfo
{
    /// <summary>
    /// The short commit this assembly was built from: the build target bakes it in when git is
    /// reachable from MSBuild, and the checked-in CommitStamp is what answers when it is not - MSBuild
    /// hosted by the IDE does not always inherit a PATH that has git on it.
    /// </summary>
    public static string Commit { get; } = ReadCommit();

    /// <summary>
    /// The repository's commit count when the source was stamped. Unlike the commit hash it is written
    /// by the tool from HEAD itself, so "is this build older than the tree" is a number to compare and
    /// not a judgement - the hash names the previous commit by construction.
    /// </summary>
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
