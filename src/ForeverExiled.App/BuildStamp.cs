using System.Reflection;

namespace ForeverExiled.App;

/// <summary>
/// Which build is running, said in the window and in the log.
/// </summary>
/// <remarks>
/// A stale binary looks exactly like a bug in the new one: the same log lines, minus the ones only the
/// new code prints. That cost a round trip here, so the short commit is baked in at build time
/// (see the AppendGitHead target in the project file) and the assembly's own timestamp says when it was
/// written — between them, "did my rebuild take?" is answered by looking at the bar.
/// </remarks>
internal static class BuildStamp
{
    /// <summary>The short commit the running assembly was built from.</summary>
    public static string Head { get; } = Read();

    /// <summary>Which build is running: commit, then when the assembly was written.</summary>
    public static string Line { get; } = Compose();

    private static string Read()
    {
        foreach (var attribute in typeof(BuildStamp).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attribute.Key, "GitHead", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(attribute.Value))
            {
                return attribute.Value.Trim();
            }
        }

        return "unknown";
    }

    private static string Compose()
    {
        var location = typeof(BuildStamp).Assembly.Location;
        if (string.IsNullOrEmpty(location) || !File.Exists(location))
        {
            return Head;
        }

        return $"{Head} · {File.GetLastWriteTime(location):yyyy-MM-dd HH:mm}";
    }
}
