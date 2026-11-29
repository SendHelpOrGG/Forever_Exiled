using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Views;
using ForeverExiled.Core.Analysis;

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
        ThemeManager.Initialize(this, services.GetRequiredService<SnapshotStore>().LoadSettings().Theme);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = _services.GetRequiredService<MainPage>();

        return new Window(page)
        {
            Title = "Forever Exiled — PoE 1 Cluster Meta",
            Width = 1500,
            Height = 920,
            // the lab is 470 + a centre column + a rail: 1180 left the centre with ~170px, so a
            // skill name had nowhere to go. The window now stops before the layout breaks.
            MinimumWidth = 1280,
            MinimumHeight = 760,
        };
    }
}
