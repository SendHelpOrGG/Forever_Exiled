using Microsoft.Extensions.DependencyInjection;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views;
using ForeverExiled.Core.Analysis;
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
                fonts.AddFont("Inter-Regular.ttf", "Inter");
                fonts.AddFont("Inter-SemiBold.ttf", "InterSemiBold");
                fonts.AddFont("Inter-Bold.ttf", "InterBold");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // ---- core services
        builder.Services.AddSingleton(_ => new PoeNinjaClient());
        builder.Services.AddSingleton(_ => new SnapshotStore(
            Path.Combine(FileSystem.Current.AppDataDirectory, "forever-exiled")));
        builder.Services.AddSingleton<SyncService>();
        builder.Services.AddSingleton<MetaAnalyzer>();

        // ---- mvvm
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainPage>();

        return builder.Build();
    }
}
