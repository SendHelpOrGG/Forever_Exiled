using System.Text.Json;
using ForeverExiled.Core.Models;

namespace ForeverExiled.Core.Analysis;

/// <summary>
/// The bundled document. It lets the app open with a fully populated UI on a machine that has
/// never seen a live source, and every screen it feeds admits what it is - the footer calls the
/// version a sample dataset, and a screen that can come up empty says so in the sample's terms - so
/// it can never be mistaken for a league.
/// </summary>
public static class SampleData
{
    private const string ResourceName = "ForeverExiled.Core.Resources.demo-snapshot.json";

    private static SnapshotDocument? _cached;

    public static SnapshotDocument Load()
    {
        if (_cached is not null)
        {
            return _cached;
        }

        var assembly = typeof(SampleData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            _cached = new SnapshotDocument
            {
                LeagueUrl = "sample",
                LeagueName = "Sample",
                Source = SnapshotDocument.SourceSample,
            };
            return _cached;
        }

        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        var document = JsonSerializer.Deserialize<SnapshotDocument>(json, AppStore.JsonOptions)
                       ?? new SnapshotDocument();
        document.Source = SnapshotDocument.SourceSample;
        // the sample ships in the repo and is read by the app and by the 8080 preview, so it is
        // repaired here for the same reason a cached league is: shares measured against the
        // skill's league-wide count do not add up to 100
        ClassShares.Repair(document);
        NotableNames.Repair(document);
        _cached = document;
        return _cached;
    }

    public static SnapshotDocument LoadCopy()
    {
        var json = JsonSerializer.Serialize(Load(), AppStore.JsonOptions);
        return JsonSerializer.Deserialize<SnapshotDocument>(json, AppStore.JsonOptions)
               ?? new SnapshotDocument();
    }
}
