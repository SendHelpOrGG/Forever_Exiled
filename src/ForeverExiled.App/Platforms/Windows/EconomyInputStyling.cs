using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using WinColor = Windows.UI.Color;
using WinControl = Microsoft.UI.Xaml.Controls.Control;
using WinSolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using WinThickness = Microsoft.UI.Xaml.Thickness;
using WinVerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment;

namespace ForeverExiled.App.Platforms.Windows;

/// <summary>
/// Lets the rounded MAUI Border own the input chrome. WinUI's default Entry/Picker frame otherwise
/// draws a second rectangular border (and a bottom focus rule) inside the pill-shaped surface.
/// The theme resources matter as well as the control properties: WinUI's focus/hover template states
/// can replace BorderBrush and BorderThickness after those properties have been set.
/// </summary>
internal static class EconomyInputStyling
{
    private const string ContactEmailId = "EconomyContactEmail";
    private const string MarketSearchId = "EconomyMarketSearch";
    private const string LeaguePickerId = "EconomyLeaguePicker";
    private const string ApplyStylingMapping = "EconomyInputStyling";

    private static readonly string[] TextBoxBorderBrushResources =
    [
        "TextControlBorderBrush",
        "TextControlBorderBrushPointerOver",
        "TextControlBorderBrushFocused",
        "TextControlBorderBrushDisabled",
        "TextControlButtonBackground",
        "TextControlButtonBackgroundPointerOver",
        "TextControlButtonBackgroundPressed",
        "TextControlButtonBackgroundDisabled",
        "TextControlButtonBorderBrush",
        "TextControlButtonBorderBrushPointerOver",
        "TextControlButtonBorderBrushPressed",
    ];

    private static readonly string[] TextBoxBorderThicknessResources =
    [
        "TextControlBorderThemeThickness",
        "TextControlBorderThemeThicknessPointerOver",
        "TextControlBorderThemeThicknessFocused",
    ];

    private static readonly string[] ComboBoxBorderBrushResources =
    [
        "ComboBoxBackground",
        "ComboBoxBackgroundPointerOver",
        "ComboBoxBackgroundPressed",
        "ComboBoxBackgroundDisabled",
        "ComboBoxBackgroundUnfocused",
        "ComboBoxBorderBrush",
        "ComboBoxBorderBrushPointerOver",
        "ComboBoxBorderBrushPressed",
        "ComboBoxBorderBrushDisabled",
        "ComboBoxBackgroundBorderBrushFocused",
        "ComboBoxBackgroundBorderBrushUnfocused",
    ];

    private static readonly string[] ComboBoxBorderThicknessResources =
    [
        "ComboBoxBorderThemeThickness",
        "ComboBoxBorderThemeThicknessFocused",
        "ComboBoxBackgroundBorderThemeThicknessFocused",
    ];

    public static void Register()
    {
        // The unique mapping runs at the end of the handler's full property pass, so the AutomationId
        // and transparent Background are already in place. Reapply after later Background updates too,
        // since WinUI refreshes its theme resources as part of that mapping.
        EntryHandler.Mapper.AppendToMapping(ApplyStylingMapping, ApplyEntryStyle);
        EntryHandler.Mapper.AppendToMapping(nameof(IView.Background), ApplyEntryStyle);
        PickerHandler.Mapper.AppendToMapping(ApplyStylingMapping, ApplyPickerStyle);
        PickerHandler.Mapper.AppendToMapping(nameof(IView.Background), ApplyPickerStyle);
    }

    private static void ApplyEntryStyle(IEntryHandler handler, IEntry view)
    {
        if (view is Entry entry &&
            (entry.AutomationId == ContactEmailId || entry.AutomationId == MarketSearchId) &&
            handler.PlatformView is WinControl control)
        {
            RemoveNativeFrame(control, TextBoxBorderBrushResources, TextBoxBorderThicknessResources);
        }
    }

    private static void ApplyPickerStyle(IPickerHandler handler, IPicker view)
    {
        if (view is Picker picker && picker.AutomationId == LeaguePickerId &&
            handler.PlatformView is WinControl control)
        {
            RemoveNativeFrame(control, ComboBoxBorderBrushResources, ComboBoxBorderThicknessResources);
        }
    }

    private static void RemoveNativeFrame(WinControl control, string[] brushResourceKeys,
        string[] thicknessResourceKeys)
    {
        var transparent = new WinSolidColorBrush(WinColor.FromArgb(0, 0, 0, 0));
        control.Background = transparent;
        control.BorderBrush = transparent;
        control.BorderThickness = new WinThickness(0);
        control.Padding = new WinThickness(0);
        control.VerticalContentAlignment = WinVerticalAlignment.Center;

        // Theme states (especially TextBox's focused underline) read these local resources and can
        // override the properties above. Keep every state transparent so only the rounded MAUI Border
        // remains visible, including while a field is focused or hovered.
        foreach (var key in brushResourceKeys)
        {
            control.Resources[key] = transparent;
        }

        foreach (var key in thicknessResourceKeys)
        {
            control.Resources[key] = new WinThickness(0);
        }
    }
}
