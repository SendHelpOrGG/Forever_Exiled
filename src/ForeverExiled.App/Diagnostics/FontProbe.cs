using System.Diagnostics;

namespace ForeverExiled.App.Diagnostics;

/// <summary>
/// Whether the app's own typeface is actually on screen.
///
/// Registering a font and rendering one are two different things. `ConfigureFonts` records an
/// alias; on unpackaged Windows the URI that alias turns into never loads (there is no package to
/// resolve it against), the exception is swallowed with a log line, and every label quietly falls
/// back to the system face. Nothing on screen says so — the app looks *almost* right, in a
/// narrower, heavier font — so the footer says it instead, but only when something is wrong.
///
/// The file has to be beside the executable, because that is what the platform family the mapping
/// builds (<c>Inter.ttf#Inter</c>) resolves against. And the mapping has to have run, because a
/// face that is present but never named is a face that is not drawn. Both are asked here.
/// </summary>
internal static class FontProbe
{
    /// <summary>
    /// Returns an empty string when the typeface is in place, or a short line naming the half that
    /// is missing — short because it is shown in the footer, and the Output window carries the
    /// detail.
    /// </summary>
    public static async Task<string> VerifyAsync()
    {
        var missing = Platforms.Windows.UnpackagedFonts.MissingFaces();
        if (missing.Count > 0)
        {
            Debug.WriteLine(
                $"[fonts] {string.Join(", ", missing)} is not beside the executable " +
                $"({AppContext.BaseDirectory}). Every label is being drawn in the system face. " +
                "Check the <MauiFont> items and the Content/CopyToOutputDirectory rule in the csproj.");

            return "Inter not in build";
        }

        // labels map their family at first layout, which is after OnAppearing returns but well
        // inside this wait; a mapping that has not touched a single view by now is not going to
        foreach (var _ in Enumerable.Range(0, 30))
        {
            if (Platforms.Windows.UnpackagedFonts.Mapped > 0)
            {
                Debug.WriteLine(
                    $"[fonts] Inter.ttf#Inter resolved beside the executable; " +
                    $"{Platforms.Windows.UnpackagedFonts.Mapped} views given the family.");
                return string.Empty;
            }

            await Task.Delay(20);
        }

        Debug.WriteLine(
            "[fonts] the faces are beside the executable but no view was given the family — " +
            "Platforms.Windows.UnpackagedFonts.Register() is not wired into MauiProgram, or ran after " +
            "the first page was built.");

        return "Inter not applied";
    }
}
