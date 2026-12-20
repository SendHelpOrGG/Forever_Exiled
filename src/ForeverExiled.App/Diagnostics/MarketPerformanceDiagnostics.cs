using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ForeverExiled.App.Diagnostics;

/// <summary>
/// Low-volume Market diagnostics for Visual Studio's Debug output. Loaded/attached row counts are
/// MAUI template-row proxies for native realization, not a claim about exact WinUI viewport items.
/// In Debug, FOREVEREXILED_MARKET_FLOW_OFF=1 skips only the row motion for an A/B comparison; release
/// builds keep normal behavior and omit the diagnostics.
/// </summary>
internal static class MarketPerformanceDiagnostics
{
#if DEBUG
    private static readonly object Sync = new();
    private static readonly int[] FlowStartsByIndex = new int[11];
    private static readonly bool _flowAnimationsDisabled = string.Equals(
        Environment.GetEnvironmentVariable("FOREVEREXILED_MARKET_FLOW_OFF"), "1", StringComparison.Ordinal);
    private static long _filterNumber;
    private static string _category = "(none)";
    private static int _attachedRows;
    private static int _loadedRows;
    private static int _activeFlows;
    private static int _attachedAtStart;
    private static int _loadedAtStart;
    private static int _activeFlowsAtStart;
    private static int _peakAttachedRows;
    private static int _peakLoadedRows;
    private static int _peakActiveFlows;
    private static int _attachedEvents;
    private static int _detachedEvents;
    private static int _loadedEvents;
    private static int _unloadedEvents;
    private static int _flowStarts;
    private static int _flowFinishes;
    private static int _flowCancellations;
    private static int _activitySnapshotPending;
#endif

    public static bool FlowAnimationsDisabled
    {
        get
        {
#if DEBUG
            return _flowAnimationsDisabled;
#else
            return false;
#endif
        }
    }

    [Conditional("DEBUG")]
    public static void BeginFilter()
    {
#if DEBUG
        lock (Sync)
        {
            _filterNumber++;
            _attachedAtStart = _attachedRows;
            _loadedAtStart = _loadedRows;
            _activeFlowsAtStart = _activeFlows;
            _peakAttachedRows = _attachedRows;
            _peakLoadedRows = _loadedRows;
            _peakActiveFlows = _activeFlows;
            _attachedEvents = 0;
            _detachedEvents = 0;
            _loadedEvents = 0;
            _unloadedEvents = 0;
            _flowStarts = 0;
            _flowFinishes = 0;
            _flowCancellations = 0;
            Array.Clear(FlowStartsByIndex, 0, FlowStartsByIndex.Length);
        }
#endif
    }

    [Conditional("DEBUG")]
    public static void LogFilter(
        string category,
        bool searchActive,
        string sort,
        int sourceRows,
        int categoryRows,
        int resultRows,
        double categoryMs,
        double scaleMs,
        double sortAndIndexMs,
        double resetMs,
        double totalMs)
    {
#if DEBUG
        long filterNumber;
        lock (Sync)
        {
            _category = category;
            filterNumber = _filterNumber;
        }

        Debug.WriteLine(
            $"[market-perf] filter#{filterNumber} category={category} sourceRows={sourceRows} " +
            $"categoryRows={categoryRows} resultRows={resultRows} searchActive={searchActive} sort={sort} " +
            $"sizing=MeasureAllItems flowMotion={(FlowAnimationsDisabled ? "off" : "on")} " +
            $"ms(category={categoryMs:F1},scaleAllRows={scaleMs:F1}," +
            $"sortIndex={sortAndIndexMs:F1},reset={resetMs:F1},total={totalMs:F1})");

        ScheduleFilterSnapshot(filterNumber, "250ms", TimeSpan.FromMilliseconds(250));
        ScheduleFilterSnapshot(filterNumber, "1500ms", TimeSpan.FromMilliseconds(1500));
#endif
    }

    [Conditional("DEBUG")]
    public static void RowAttached()
    {
#if DEBUG
        lock (Sync)
        {
            _attachedRows++;
            _attachedEvents++;
            _peakAttachedRows = Math.Max(_peakAttachedRows, _attachedRows);
        }
        ScheduleActivitySnapshot();
#endif
    }

    [Conditional("DEBUG")]
    public static void RowDetached()
    {
#if DEBUG
        lock (Sync)
        {
            _attachedRows = Math.Max(0, _attachedRows - 1);
            _detachedEvents++;
        }
        ScheduleActivitySnapshot();
#endif
    }

    [Conditional("DEBUG")]
    public static void RowLoaded()
    {
#if DEBUG
        lock (Sync)
        {
            _loadedRows++;
            _loadedEvents++;
            _peakLoadedRows = Math.Max(_peakLoadedRows, _loadedRows);
        }
        ScheduleActivitySnapshot();
#endif
    }

    [Conditional("DEBUG")]
    public static void RowUnloaded()
    {
#if DEBUG
        lock (Sync)
        {
            _loadedRows = Math.Max(0, _loadedRows - 1);
            _unloadedEvents++;
        }
        ScheduleActivitySnapshot();
#endif
    }

    [Conditional("DEBUG")]
    public static void FlowStarted(int marketListIndex)
    {
#if DEBUG
        lock (Sync)
        {
            _flowStarts++;
            _activeFlows++;
            _peakActiveFlows = Math.Max(_peakActiveFlows, _activeFlows);
            var bucket = marketListIndex < 0 ? 10 : Math.Min(marketListIndex, 9);
            FlowStartsByIndex[bucket]++;
        }
        ScheduleActivitySnapshot();
#endif
    }

    [Conditional("DEBUG")]
    public static void FlowFinished(bool canceled)
    {
#if DEBUG
        lock (Sync)
        {
            _activeFlows = Math.Max(0, _activeFlows - 1);
            _flowFinishes++;
            if (canceled) _flowCancellations++;
        }
        ScheduleActivitySnapshot();
#endif
    }

#if DEBUG
    private static void ScheduleFilterSnapshot(long filterNumber, string stage, TimeSpan delay)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay).ConfigureAwait(false);
            string? line;
            lock (Sync)
            {
                line = filterNumber == _filterNumber ? SnapshotLine(stage) : null;
            }
            if (line is not null) Debug.WriteLine(line);
        });
    }

    private static void ScheduleActivitySnapshot()
    {
        if (Interlocked.Exchange(ref _activitySnapshotPending, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            string line;
            lock (Sync) line = SnapshotLine("activity");
            Interlocked.Exchange(ref _activitySnapshotPending, 0);
            Debug.WriteLine(line);
        });
    }

    private static string SnapshotLine(string stage)
    {
        var indexStarts = string.Join(",", Enumerable.Range(0, FlowStartsByIndex.Length)
            .Select(index => $"{(index == 9 ? "9+" : index == 10 ? "?" : index.ToString(CultureInfo.InvariantCulture))}:{FlowStartsByIndex[index]}"));
        return $"[market-perf] rows filter#{_filterNumber} stage={stage} category={_category} " +
               $"attached={_attachedRows}(start={_attachedAtStart},peak={_peakAttachedRows},+{_attachedEvents}/-{_detachedEvents}) " +
               $"loaded={_loadedRows}(start={_loadedAtStart},peak={_peakLoadedRows},+{_loadedEvents}/-{_unloadedEvents}) " +
               $"flowAnimations=active:{_activeFlows}(start={_activeFlowsAtStart},peak={_peakActiveFlows}) " +
               $"started:{_flowStarts},finished:{_flowFinishes},canceled:{_flowCancellations},indexStarts:[{indexStarts}]";
    }
#endif
}
