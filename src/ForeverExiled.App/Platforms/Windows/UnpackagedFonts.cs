using Microsoft.Maui;
using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

// the SDK imports Microsoft.Maui.Controls globally as well, so a platform control named by its
// bare type is ambiguous (CS0104: Button is the one that bites). Aliases, not another using.
using WinButton = Microsoft.UI.Xaml.Controls.Button;
using WinComboBox = Microsoft.UI.Xaml.Controls.ComboBox;
using WinTextBlock = Microsoft.UI.Xaml.Controls.TextBlock;
using WinTextBox = Microsoft.UI.Xaml.Controls.TextBox;

namespace ForeverExiled.App.Platforms.Windows;

/// <summary>
/// The app's typeface, on the only platform it ships for, in the only mode it ships in.
///
/// This app is unpackaged (<c>WindowsPackageType=None</c>), and on unpackaged Windows a font that
/// lives beside the executable cannot be reached through the URI MAUI builds for it. The font
/// registrar finds the file — it does exist, at the app root — and hands back
/// <c>ms-appx:///Inter.ttf</c>; the text stack asks the package for that path, there is no package,
/// and every glyph silently falls back to Segoe UI. Win2D's <c>CanvasFontSet</c> throws in unpackaged
/// apps too, so even the family-name lookup inside MAUI fails quietly.
///
/// The form unpackaged Windows does understand is a bare relative name — <c>Inter.ttf#Inter</c>,
/// resolved against the folder the executable sits in, which is the first place MAUI's registrar
/// looks and the destination the csproj copies the faces to. So after MAUI has mapped the font, this
/// replaces the family with that form on labels, buttons, entries and pickers, and on every run
/// inside a formatted label, because a span's font is mapped on its own and would otherwise put the
/// system face back inside the sentence.
/// </summary>
internal static class UnpackagedFonts
{
    /// <summary>Family name to file name — the alias, the file and the family inside it all agree.</summary>
    private static readonly Dictionary<string, string> FaceByFamily = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Inter"] = "Inter.ttf",
        ["InterSemiBold"] = "InterSemiBold.ttf",
        ["InterBold"] = "InterBold.ttf",
    };

    private static int _mapped;

    /// <summary>
    /// How many views have been given a family so far. Zero once the app is on screen means the
    /// mapping never ran — the one fault the pixels cannot report, since the fallback is silent.
    /// </summary>
    public static int Mapped => Volatile.Read(ref _mapped);

    /// <summary>The faces the mapping needs but cannot find beside the executable.</summary>
    public static IReadOnlyList<string> MissingFaces() =>
        FaceByFamily.Values
            .Where(file => !File.Exists(Path.Combine(AppContext.BaseDirectory, file)))
            .ToList();

    public static void Register()
    {
        // "Font" is the key MAUI's own handlers use for the family, so appending runs after their
        // mapping — on first layout and on every change after it.
        LabelHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), ApplyLabelFamily);

        // text is mapped after font, and a formatted label rebuilds its inlines when it is: mapping
        // text as well is what keeps the runs' families from reverting to the ones that cannot load
        LabelHandler.Mapper.AppendToMapping(nameof(ILabel.Text), ApplyLabelFamily);

        EntryHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, view) =>
            ApplyInputFamily(handler.PlatformView, view.Font));
        PickerHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, view) =>
            ApplyInputFamily(handler.PlatformView, view.Font));

        ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, view) =>
        {
            // IButton itself carries no font: ITextButton is the shape with text in it
            if (handler.PlatformView is WinButton button
                && view is ITextButton text
                && TryResolve(text.Font, out var family))
            {
                button.FontFamily = family;
            }
        });
    }

    private static void ApplyLabelFamily(ILabelHandler handler, ILabel view)
    {
        if (handler.PlatformView is WinTextBlock block && TryResolve(view.Font, out var family))
        {
            block.FontFamily = family;
            ApplyRuns(block, family);
        }
    }

    private static void ApplyInputFamily(object platformView, Microsoft.Maui.Font font)
    {
        if (!TryResolve(font, out var family))
        {
            return;
        }

        switch (platformView)
        {
            case WinTextBox textBox:
                textBox.FontFamily = family;
                break;
            case WinComboBox comboBox:
                comboBox.FontFamily = family;
                break;
        }
    }

    /// <summary>
    /// Spans in a formatted label are mapped one by one, so each run carries its own family. A run
    /// that names one of the app's faces gets the bare form too; one that names nothing follows the
    /// label.
    /// </summary>
    private static void ApplyRuns(WinTextBlock block, FontFamily family)
    {
        var inlines = block.Inlines;
        if (inlines is null || inlines.Count == 0)
        {
            return;
        }

        foreach (var inline in inlines)
        {
            if (inline is not Run run)
            {
                continue;
            }

            run.FontFamily = NamedFace(run.FontFamily?.Source) ?? family;
        }
    }

    /// <summary>The bare form for a family whose source names one of the app's files, if it does.</summary>
    private static FontFamily? NamedFace(string? source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return null;
        }

        foreach (var face in FaceByFamily)
        {
            if (source.Contains(face.Value, StringComparison.OrdinalIgnoreCase))
            {
                return new FontFamily($"{face.Value}#{face.Key}");
            }
        }

        return null;
    }

    // qualified: the SDK imports Microsoft.Maui.Graphics globally, so a bare Font is ambiguous
    private static bool TryResolve(Microsoft.Maui.Font font, out FontFamily family)
    {
        family = null!;

        if (string.IsNullOrWhiteSpace(font.Family) || !FaceByFamily.TryGetValue(font.Family, out var file))
        {
            return false;
        }

        // the file has to be beside the executable, or the name below resolves to nothing and the
        // platform falls back without complaint (Diagnostics/FontProbe reports that case out loud)
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, file)))
        {
            return false;
        }

        Interlocked.Increment(ref _mapped);
        family = new FontFamily($"{file}#{font.Family}");
        return true;
    }
}
