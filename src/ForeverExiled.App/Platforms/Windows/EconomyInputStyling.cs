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
/// </summary>
internal static class EconomyInputStyling
{
    private const string ContactEmailId = "EconomyContactEmail";
    private const string MarketSearchId = "EconomyMarketSearch";
    private const string LeaguePickerId = "EconomyLeaguePicker";

    public static void Register()
    {
        EntryHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view is Entry entry &&
                (entry.AutomationId == ContactEmailId || entry.AutomationId == MarketSearchId) &&
                handler.PlatformView is WinControl control)
            {
                RemoveNativeFrame(control);
            }
        });

        PickerHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view is Picker picker && picker.AutomationId == LeaguePickerId &&
                handler.PlatformView is WinControl control)
            {
                RemoveNativeFrame(control);
            }
        });
    }

    private static void RemoveNativeFrame(WinControl control)
    {
        var transparent = new WinSolidColorBrush(WinColor.FromArgb(0, 0, 0, 0));
        control.Background = transparent;
        control.BorderBrush = transparent;
        control.BorderThickness = new WinThickness(0);
        control.Padding = new WinThickness(0);
        control.VerticalContentAlignment = WinVerticalAlignment.Center;
    }
}
