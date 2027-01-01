using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Views;
using ForeverExiled.App.Models;
using ForeverExiled.App.Services;

namespace ForeverExiled.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private Window? _window;
    private string? _builtThemeId;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        UserAppTheme = AppTheme.Dark;

        // before the window exists, so the first frame is already in the user's palette: the XAML
        // layer asks for every colour as a DynamicResource, and this is the dictionary it finds
        var store = services.GetRequiredService<AppStore>();
        ThemeManager.Initialize(this, store.LoadSettings().Theme);

        // and once more on the way in: a run that was killed rather than closed never reached the
        // close handler, and its log would otherwise sit at the top of this run's
        store.RollLogs();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = _services.GetRequiredService<MainPage>();
        _builtThemeId = ThemeManager.Current.Id;

        var window = new Window(page)
        {
            Title = "Forever Exiled — PoE 1 Economy & Build Meta",
            Width = 1500,
            Height = 920,
            // the lab is 470 + a centre column + a rail: 1180 left the centre with ~170px, so a
            // skill name had nowhere to go. The window now stops before the layout breaks.
            MinimumWidth = 1280,
            MinimumHeight = 760,
        };

        _window = window;

        // Reinstall after the native root exists so its first DynamicResource-backed background paint
        // uses the saved palette instead of waiting for the user to change themes.
        window.Created += (_, _) => ThemeManager.ReapplyCurrent();

        // Trigger-set palette colours do not repaint when the palette dictionary is swapped. Build a
        // fresh page tree after the new palette is installed so every tab, pill, row and nav tile
        // takes the new colours on its first layout.
        ThemeManager.Changed += OnThemeChanged;

        // the log is one run's, not the installation's: closing the window ends it, and the run that
        // ended is kept as previous.log rather than thrown away
        window.Destroying += (_, _) =>
        {
            ThemeManager.Changed -= OnThemeChanged;
            _services.GetRequiredService<EconomyService>().Stop();
            _services.GetRequiredService<AppStore>().RollLogs();
        };
        return window;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (ThemeManager.Current.Id == _builtThemeId)
        {
            return;
        }

        // Let the click that picked the palette finish before the page under it is replaced.
        Dispatcher.Dispatch(() =>
        {
            if (_window is null || ThemeManager.Current.Id == _builtThemeId)
            {
                return;
            }

            _builtThemeId = ThemeManager.Current.Id;
            if (_window.Page is MainPage previous)
            {
                previous.Detach();
            }

            _window.Page = _services.GetRequiredService<MainPage>();
        });
    }
}
