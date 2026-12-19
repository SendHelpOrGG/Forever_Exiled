using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Views;
using ForeverExiled.App.Models;
using ForeverExiled.App.Services;

namespace ForeverExiled.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;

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

        // Reinstall after the native root exists so its first DynamicResource-backed background paint
        // uses the saved palette instead of waiting for the user to change themes.
        window.Created += (_, _) => ThemeManager.ReapplyCurrent();

        // the log is one run's, not the installation's: closing the window ends it, and the run that
        // ended is kept as previous.log rather than thrown away
        window.Destroying += (_, _) =>
        {
            _services.GetRequiredService<EconomyService>().Stop();
            _services.GetRequiredService<AppStore>().RollLogs();
        };
        return window;
    }
}
