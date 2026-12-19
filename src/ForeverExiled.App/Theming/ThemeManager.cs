using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Theming;

/// <summary>
/// The one place a palette becomes the running application's palette.
///
/// The XAML layer never names a colour: every colour and brush it asks for is a DynamicResource,
/// so replacing the palette dictionary at index 0 of the application's merged dictionaries repaints
/// the whole app in place — window chrome, sidebar, cards, bars, chips, pills, shadows and the
/// gradients the depth pass is built on — without rebuilding a single view or losing a selection.
///
/// The choice itself belongs to the user's settings (AppSettings.Theme), not to this class: the
/// manager applies, the view model persists.
/// </summary>
public static class ThemeManager
{
    private static Application? _app;
    private static ResourceDictionary? _palette;

    /// <summary>The palette the app is wearing right now.</summary>
    public static ThemeTokens Current { get; private set; } = ThemeCatalog.Default;

    /// <summary>Raised after a palette has been installed. The picker listens; nothing else has to.</summary>
    public static event EventHandler? Changed;

    /// <summary>
    /// Installs the saved palette (or the default one) before the first page is created, so the app
    /// opens in the right colours instead of flashing the default first.
    /// </summary>
    public static void Initialize(Application app, string? id)
    {
        _app = app;
        Install(ThemeCatalog.Find(id) ?? ThemeCatalog.Default);
    }

    /// <summary>
    /// Reinstalls the selected palette after the native window is created. Some platform roots miss
    /// the pre-window resource installation for their first background paint; replacing the palette
    /// once the window exists makes DynamicResource backgrounds pick up the saved theme immediately.
    /// </summary>
    public static void ReapplyCurrent()
    {
        if (_app is null && Application.Current is Application running)
        {
            _app = running;
        }

        if (_app is not null)
        {
            Install(Current);
        }
    }

    /// <summary>
    /// Repaints the running app. Returns false when the palette was already the current one, so a
    /// re-click on the active swatch does no work.
    /// </summary>
    public static bool Apply(string? id)
    {
        var theme = ThemeCatalog.Find(id) ?? ThemeCatalog.Default;
        if (_palette is not null && theme.Id == Current.Id)
        {
            return false;
        }

        if (_app is null && Application.Current is Application running)
        {
            _app = running;
        }

        if (_app is null)
        {
            // too early (or a design-time host): still record the choice so the first paint uses it
            Current = theme;
            return false;
        }

        Install(theme);
        return true;
    }

    /// <summary>
    /// A palette colour by key, for the handful of places a colour is picked in code instead of XAML
    /// (a status dot, a shadow that is computed). Returns transparent before the first palette is
    /// installed so nothing throws at design time.
    /// </summary>
    public static Color ColorOf(string key) =>
        _palette is not null && _palette.TryGetValue(key, out var value) && value is Color colour
            ? colour
            : Colors.Transparent;

    private static void Install(ThemeTokens theme)
    {
        var palette = ThemeCatalog.Build(theme);
        var merged = _app!.Resources.MergedDictionaries;

        if (_palette is not null)
        {
            merged.Remove(_palette);
        }

        // MergedDictionaries offers Add/Remove/Clear only — and the position does not matter:
        // the styles and the Atrium kit name colours but never define them, so this palette is the
        // single owner of every colour key and any order resolves to it.
        merged.Add(palette);
        _palette = palette;
        Current = theme;
        Changed?.Invoke(typeof(ThemeManager), EventArgs.Empty);
    }
}
