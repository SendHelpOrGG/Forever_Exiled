using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.Theming;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views;
using ForeverExiled.Core.Analysis;
using ForeverExiled.App.Services;
using ForeverExiled.Core.Net;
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

        // and MAUI's Windows tracking conversion assumes a 16px em, so a stylesheet's em value has
        // to be set on the platform control rather than passed through: the 46px title was 2.9x
        // tighter than the study
        Platforms.Windows.EmCharacterSpacing.Register();
#endif

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // ---- core services
        builder.Services.AddSingleton(_ => new PoeNinjaClient());
        builder.Services.AddSingleton(_ => new SnapshotStore(
            Path.Combine(FileSystem.Current.AppDataDirectory, "forever-exiled")));
        builder.Services.AddSingleton(provider =>
        {
            var sync = new SyncService(
                provider.GetRequiredService<PoeNinjaClient>(),
                provider.GetRequiredService<SnapshotStore>());

            // poe.ninja sends per-passive counts as one search dimension; the crawler has to know
            // which names are cluster-jewel notables to recognise that bucket, and the table that
            // knows them is the one behind the item card, so it is lent to the crawler from here
            sync.IsClusterNotable = NotableWeights.Knows;
            sync.CanonicalNotable = NotableWeights.Canonical;

            // and the browser the pages are read in: poe.ninja refuses the HTTP client outright, and
            // a page that renders for the reader has to be read by something that renders
            sync.PageReader = BrowserPageReader.Shared;
            // and the same browser for the character pages, which are read by the client rather than by
            // the crawl: one seam, lent twice, so a character is never asked for over a route the site
            // answers with a 403 or a 404
            sync.Client.PageReader = BrowserPageReader.Shared;
            BrowserPageReader.Shared.Log = message => sync.Client.Log?.Invoke(message);
            return sync;
        });
        builder.Services.AddSingleton<MetaAnalyzer>();

        // ---- mvvm
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainPage>();

        return builder.Build();
    }
}
