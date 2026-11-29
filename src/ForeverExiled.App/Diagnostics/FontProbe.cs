using System.Diagnostics;
using Microsoft.Maui.Storage;

namespace ForeverExiled.App.Diagnostics;

/// <summary>
/// Whether the app's own typeface is actually in the build.
///
/// Registering a font and shipping it are two different things, and MAUI fails the second one
/// silently: `ConfigureFonts` records an alias, the Windows font registrar looks for the file in the
/// app package, and if it is not there the lookup throws, the exception is swallowed with a log
/// line, and every label quietly renders in the system face. Nothing on screen says so — the app
/// looks *almost* right, in a narrower, heavier font, and the only way to notice is to compare a
/// screenshot against the stylesheet by hand.
///
/// So this asks the question directly, using the same four locations MAUI's Windows registrar
/// searches, in the same order. A font found at any of them is the font the alias will resolve to.
/// </summary>
internal static class FontProbe
{
    /// <summary>The places MAUI looks, in its order (FontRegistrar.LoadNativeAppFont).</summary>
    private static readonly string[] Candidates =
    {
        "Inter.ttf",
        "Assets/Inter.ttf",
        "Fonts/Inter.ttf",
        "Assets/Fonts/Inter.ttf",
    };

    /// <summary>
    /// Returns an empty string when the font is packaged, or a short line naming the fault when it
    /// is not — short because it is shown in the footer, and the Output window is where the detail
    /// belongs.
    /// </summary>
    public static async Task<string> VerifyAsync()
    {
        foreach (var candidate in Candidates)
        {
            try
            {
                using var probe = await FileSystem.Current.OpenAppPackageFileAsync(candidate);
                Debug.WriteLine($"[fonts] Inter is packaged at '{candidate}'; the alias resolves to it.");
                return string.Empty;
            }
            catch (FileNotFoundException)
            {
                // not in this location — the next candidate is where MAUI looks next
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[fonts] probing '{candidate}' raised {ex.GetType().Name}: {ex.Message}");
            }
        }

        Debug.WriteLine(
            "[fonts] Inter is NOT in the app package. Every label is being drawn in the system face. " +
            "Check that the csproj still carries <MauiFont Include=\"Resources/Fonts/*\" /> and that " +
            "the three files are in Resources/Fonts.");

        return "Inter not in build";
    }
}
