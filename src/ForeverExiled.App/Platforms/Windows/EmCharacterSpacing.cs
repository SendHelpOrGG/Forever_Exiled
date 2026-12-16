using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Handlers;

// the SDK imports Microsoft.Maui.Controls globally, so a platform control named by its bare type is
// ambiguous (CS0104: Button is the one that bites). Aliases, not another using.
using WinButton = Microsoft.UI.Xaml.Controls.Button;
using WinTextBlock = Microsoft.UI.Xaml.Controls.TextBlock;

namespace ForeverExiled.App.Platforms.Windows;

/// <summary>
/// Letter-spacing, in em, applied as em.
///
/// The stylesheet states tracking the way type is usually stated — <c>-.04em</c> on the title,
/// <c>.22em</c> on the kicker — so the app's styles carry those same numbers. MAUI's Windows handler
/// then converts with <c>CharacterSpacingExtensions.ToEm</c>:
/// <c>(int)(pt * 0.0624f * 1000)</c>. That coefficient is 1/16, i.e. it assumes every label is set
/// at a 16px em and never looks at the actual font size. At the title's 46px an intended -.04em
/// arrives as -.115em — 5.3px of pinch per gap instead of 1.84 — and the title reads as crowded no
/// matter how right the weight and size are. The error scales with the size, so the 10px caps were
/// off by only a third while the 46px title was off by nearly three times.
///
/// The platform unit is thousandths of an em, which is exactly what the stylesheet's numbers mean,
/// so this sets it from the em value directly and leaves MAUI's conversion to be overwritten.
/// </summary>
internal static class EmCharacterSpacing
{
    public static void Register()
    {
        LabelHandler.Mapper.AppendToMapping(nameof(ITextStyle.CharacterSpacing), (handler, view) =>
        {
            if (handler.PlatformView is WinTextBlock block)
            {
                Apply(block, view.CharacterSpacing);
            }
        });

        ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.CharacterSpacing), (handler, view) =>
        {
            if (handler.PlatformView is WinButton button && view is ITextButton text)
            {
                Apply(button, text.CharacterSpacing);
            }
        });
    }

    private static void Apply(object platformView, double em)
    {
        var thousandths = Thousandths(em);

        switch (platformView)
        {
            case WinTextBlock block:
                block.CharacterSpacing = thousandths;
                break;
            case WinButton button:
                button.CharacterSpacing = thousandths;
                break;
        }

        Report(platformView, em, thousandths);
    }

    /// <summary>The platform's unit: 1/1000 of an em.</summary>
    private static int Thousandths(double em) => (int)Math.Round(em * 1000, MidpointRounding.AwayFromZero);

    /// <summary>
    /// One line per distinct combination, in the Output window, so the applied tracking can be read
    /// back without a screenshot: Debug > Windows > Output.
    /// </summary>
    private static void Report(object platformView, double em, int thousandths)
    {
#if DEBUG
        var size = platformView switch
        {
            WinTextBlock block => block.FontSize,
            WinButton button => button.FontSize,
            _ => 0d,
        };

        var family = platformView switch
        {
            WinTextBlock block => block.FontFamily?.Source,
            WinButton button => button.FontFamily?.Source,
            _ => null,
        };

        if (Reported.Add($"{family}/{size:0.##}/{em}"))
        {
            Debug.WriteLine(
                $"[type] {family} at {size:0.##}px, tracking {em:0.###}em " +
                $"= {thousandths}/1000em ({em * size:0.##}px per gap)");
        }
#endif
    }

#if DEBUG
    private static readonly HashSet<string> Reported = new();
#endif
}
