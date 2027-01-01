using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Services;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views;
using ForeverExiled.App.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

namespace ForeverExiled.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        // The study's own face. preview/designs/designs.css states
        //     --ui: "Inter", "Segoe UI", system-ui, -apple-system, sans-serif
        // and sets its weights as 400 / 600 / 700. Inter is bundled rather than hoped for, so the
        // app renders what the study was drawn in on a machine that has never installed it, and
        // each weight is its own family so nothing depends on the platform's weight matching.
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Inter.ttf", "Inter");
                fonts.AddFont("InterSemiBold.ttf", "InterSemiBold");
                fonts.AddFont("InterBold.ttf", "InterBold");
            });

#if WINDOWS
        // registering is not the same as resolving: an unpackaged Windows app cannot reach a font
        // through the ms-appx URI MAUI builds, so the platform family is set by hand
        Platforms.Windows.UnpackagedFonts.Register();
        Platforms.Windows.EconomyInputStyling.Register();

        // and MAUI's Windows tracking conversion assumes a 16px em, so a stylesheet's em value has
        // to be set on the platform control rather than passed through: the 46px title was 2.9x
        // tighter than the study
        Platforms.Windows.EmCharacterSpacing.Register();
#endif

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // ---- data sources
        builder.Services.AddSingleton(_ => new AppStore(
            Path.Combine(FileSystem.Current.AppDataDirectory, "forever-exiled")));
        builder.Services.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
                MaxConnectionsPerServer = 4,
                UseCookies = false,
            };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        });
        builder.Services.AddSingleton<PoeUserAgent>();
        builder.Services.AddSingleton<RateLimitTracker>();
        builder.Services.AddSingleton<CurrencyCatalog>();
        builder.Services.AddSingleton<IconImageCache>();
        builder.Services.AddSingleton<CurrencyExchangeSource>();
        builder.Services.AddSingleton<IEconomySource>(services => services.GetRequiredService<CurrencyExchangeSource>());
        builder.Services.AddSingleton<EconomyService>();
        builder.Services.AddSingleton<MetaAnalyzer>();

        // ---- mvvm
        builder.Services.AddSingleton<MainViewModel>();
        // Transient so a palette change can rebuild the page tree: trigger-set palette colours
        // (selected rows, pills, nav tiles) do not follow a swapped palette dictionary, and a
        // fresh page resolves every trigger against the new palette.
        builder.Services.AddTransient<MainPage>();

        return builder.Build();
    }
}
