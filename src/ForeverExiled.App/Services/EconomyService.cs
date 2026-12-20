using System.Net;
using System.Net.Http.Headers;
using System.Globalization;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

/// <summary>
/// Owns Faustus network access, the hourly JSON cache, league filtering and derived prices. The UI
/// receives immutable snapshots and never performs HTTP or graph work on its thread; Economy icon
/// downloads are handled separately by the durable IconImageCache.
/// </summary>
public sealed class EconomyService
{
    private const string ContactEmailRequiredMessage = "Enter your email in setting to get Economy data updates";
    private static readonly TimeSpan RefreshGrace = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RequestSpacing = TimeSpan.FromSeconds(1);

    private sealed record CategoryIconDefinition(
        string Metadata,
        string ImageCategory,
        string FallbackImage = "",
        string LocalAsset = "");

    // Each category uses a representative PoE item icon. Prefer catalog artwork; trusted CDN and
    // metadata-derived fallbacks keep the rail populated before or without a catalog refresh.
    private static readonly IReadOnlyDictionary<string, CategoryIconDefinition> CategoryIcons =
        new Dictionary<string, CategoryIconDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["All"] = new(
                "Metadata/Items/Currency/CurrencyRerollRare",
                "Currency",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lSZXJvbGxSYXJlIiwic2NhbGUiOjF9XQ/46a2347805/CurrencyRerollRare.png"),
            ["Currency"] = new(
                "Metadata/Items/Currency/CurrencyRerollRare",
                "Currency",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lSZXJvbGxSYXJlIiwic2NhbGUiOjF9XQ/46a2347805/CurrencyRerollRare.png"),
            ["Fragments"] = new("uberbosskeyeater", "Fragments"),
            ["Timeless Emblems"] = new("legionfragmenteternal", "Timeless Emblems"),
            ["Delirium Orbs"] = new("afflictionorbcurrency", "Delirium Orbs"),
            ["Astrolabes"] = new("astrolabebestiary", "Astrolabes"),
            ["Catalysts"] = new(
                "AbrasiveCatalyst",
                "Catalysts",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0FicmFzaXZlQ2F0YWx5c3QiLCJzY2FsZSI6MX1d/aca49c3cc0/AbrasiveCatalyst.png"),
            ["Chisels"] = new("mapqualitycurrency", "Chisels"),
            ["Tainted Currency"] = new("hellscapererollrare", "Tainted Currency"),
            ["Eldritch Currency"] = new("eldritchrerollrare", "Eldritch Currency"),
            ["Lifeforce"] = new("harvestseedblue", "Lifeforce"),
            ["Threads"] = new("threadabyss", "Threads"),
            ["Runegrafts"] = new("runegraftbuffscaling", "Runegrafts"),
            ["Allflame Embers"] = new("meatsackallflamepack", "Allflame Embers"),
            ["Tattoos"] = new("ancestraltattootawhoa5", "Tattoos"),
            ["Omens"] = new("ancestralomenondeathcreateportal", "Omens"),
            ["Ducats"] = new(
                "deepwaterabysscurrency",
                "Ducats",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lNb2RWYWx1ZXMiLCJzY2FsZSI6MX1d/ec48896769/CurrencyModValues.png"),
            ["Enshrouding Crystals"] = new(
                "AfarudEnshroudingCrystal",
                "Enshrouding Crystals",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL0FmYXJ1ZEVuc2hyb3VkaW5nQ3J5c3RhbCIsInNjYWxlIjoxfV0/6e040b24a0/AfarudEnshroudingCrystal.png"),
            ["Divination Cards"] = new(
                "Metadata/Items/DivinationCards/DivinationCardHouseOfMirrors",
                "Divination Cards"),
            ["Artifacts"] = new(
                "",
                "Artifacts",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvUml0dWFsL1JpdHVhbFNwbGludGVyIiwic2NhbGUiOjF9XQ/702c7441d8/RitualSplinter.png"),
            ["Oils"] = new("mushrune1", "Oils"),
            ["Fossils"] = new(
                "AbberantFossil",
                "Fossils",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQWJiZXJhbnRGb3NzaWwiLCJzY2FsZSI6MX1d/0ebc664beb/AbberantFossil.png"),
            ["Resonators"] = new("delvestackablesocketablecurrencyreroll2", "Resonators"),
            ["Essences"] = new(
                "Anger2",
                "Essences",
                "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjIiLCJzY2FsZSI6MX1d/3963f7ecaf/Anger2.png"),
            ["Equipment"] = new("", "Equipment", LocalAsset: "gem_absolution.png"),
        };

    private readonly IEconomySource _source;
    private readonly CurrencyCatalog _catalog;
    private readonly AppStore _store;
    private readonly PoeUserAgent _userAgent;
    private readonly IconImageCache _iconCache;
    private readonly SemaphoreSlim _historyGate = new(1, 1);
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly object _sync = new();
    private readonly object _publishSync = new();
    private readonly SortedDictionary<long, CurrencyExchangeDigest> _digests = new();
    private readonly HashSet<long> _unavailableHours = new();
    private CancellationTokenSource? _stop;
    private Task? _backgroundTask;
    private int _historyHours = 24;
    private string _league = string.Empty;
    private string _contactEmail = string.Empty;
    private bool _autoRefresh = true;
    private bool _showPrivateLeagues;
    private bool _useCurrentLeague;
    private bool _started;
    private bool _haltedForRateLimit;
    private bool _completedInitialSync;
    private bool _needsCacheReload;
    private bool _needsCachePrune;
    private bool _settingsPendingSave;
    private long _cacheSettingsVersion;
    private long _configurationVersion;
    private DateTimeOffset? _nextRefreshAt;
    private EconomySnapshot _snapshot = new();

    public EconomyService(
        IEconomySource source,
        CurrencyCatalog catalog,
        AppStore store,
        PoeUserAgent userAgent,
        IconImageCache iconCache)
    {
        _source = source;
        _catalog = catalog;
        _store = store;
        _userAgent = userAgent;
        _iconCache = iconCache;
        _iconCache.MarketCoverageChanged += OnIconMarketCoverageChanged;
    }

    public event Action<EconomySnapshot>? SnapshotChanged;

    public event Action<IReadOnlyList<EconomyLeague>>? LeaguesChanged;

    public event Action<string>? DefaultLeagueResolved;

    public event Action<EconomyIconCoverage>? MarketIconCoverageChanged;

    /// <summary>Updates the Market icon-cache coverage displayed in the Economy header.</summary>
    public void TrackMarketIconCoverage(IReadOnlyList<EconomyPricePoint> markets) =>
        _iconCache.TrackMarketCoverage(markets);

    private void OnIconMarketCoverageChanged(EconomyIconCoverage coverage) =>
        MarketIconCoverageChanged?.Invoke(coverage);

    public EconomySnapshot CurrentSnapshot
    {
        get
        {
            lock (_sync) return _snapshot;
        }
    }

    public IReadOnlyList<EconomyLeague> Leagues => _catalog.VisibleLeagues(_showPrivateLeagues);

    public string LeagueId
    {
        get { lock (_sync) return _league; }
    }

    public bool HasValidContactEmail => _userAgent.HasValidContactEmail;

    /// <summary>Returns the representative game item art used by one Market category row.</summary>
    public string GetCategoryIcon(string category)
    {
        if (!CategoryIcons.TryGetValue(category, out var definition))
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(definition.LocalAsset))
        {
            return definition.LocalAsset;
        }

        EconomyCatalogItem? item = string.IsNullOrWhiteSpace(definition.Metadata)
            ? null
            : _catalog.Resolve(definition.Metadata);
        if (string.IsNullOrWhiteSpace(item?.Image))
        {
            var categoryItem = _catalog.Items
                .Where(candidate => candidate.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Image))
                .OrderBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (categoryItem is not null)
            {
                item = categoryItem;
            }
        }

        var image = item?.Image;
        if (string.IsNullOrWhiteSpace(image))
        {
            image = definition.FallbackImage;
        }

        var metadata = item?.Metadata ?? definition.Metadata;
        var name = item?.Name ?? string.Empty;
        return EconomyAnalyzer.MakeImageUri(image ?? string.Empty, metadata, name, definition.ImageCategory);
    }

    /// <summary>Resolves a catalog entity with a CDN-ready icon for the Economy flip rows.</summary>
    public EconomyCatalogItem ResolveDisplayItem(string metadataOrAlias)
    {
        var item = _catalog.Resolve(metadataOrAlias);
        var image = EconomyAnalyzer.MakeImageUri(item.Image, item.Metadata, item.Name, item.Category);
        return item with { Image = image };
    }

    public void Initialize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_sync)
        {
            if (_started) return;
            _started = true;
            _historyHours = NormalizeHistoryHours(settings.EconomyHistoryHours);
            _league = settings.EconomyLeague?.Trim() ?? string.Empty;
            _useCurrentLeague = _league.Length == 0;
            _contactEmail = settings.ContactEmail?.Trim() ?? string.Empty;
            _autoRefresh = settings.AutoRefreshEconomy;
            _showPrivateLeagues = settings.ShowPrivateLeagues;
            _settingsPendingSave = false;
            _stop = new CancellationTokenSource();
        }

        UpdateUserAgent(_contactEmail);
        var cachedCatalog = _store.LoadEconomyCatalog();
        var savedState = _store.LoadEconomyState();
        _nextRefreshAt = savedState.NextRefreshAt;
        if (string.IsNullOrWhiteSpace(_league))
        {
            _league = _catalog.CurrentSoftcoreLeague()?.Id
                ?? _store.LoadEconomySnapshot()?.League
                ?? savedState.League
                ?? string.Empty;
        }

        LoadRawDigests(_historyHours);
        var cachedSnapshot = _store.LoadEconomySnapshot();
        if (_digests.Count > 0 && _league.Length > 0)
        {
            PublishSnapshot("Using saved Faustus history.");
        }
        else if (cachedSnapshot is not null &&
                 (_league.Length == 0 || string.Equals(cachedSnapshot.League, _league, StringComparison.OrdinalIgnoreCase)))
        {
            // Older saved prices may contain synthesized /image URLs. Rebind their item icons from
            // the current catalog even when raw hourly digests aren't available to rebuild prices.
            cachedSnapshot = EconomyAnalyzer.RefreshImageUris(cachedSnapshot, _catalog);
            lock (_sync) _snapshot = cachedSnapshot;
            try
            {
                _store.SaveEconomySnapshot(cachedSnapshot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The refreshed in-memory snapshot remains usable when the cache folder is read-only.
            }
            SnapshotChanged?.Invoke(cachedSnapshot);
        }
        else
        {
            PublishSnapshot(_userAgent.HasValidContactEmail
                ? "Waiting for the first closed-hour digest."
                : ContactEmailRequiredMessage);
        }

        _backgroundTask = Task.Run(() => BackgroundLoopAsync(_stop.Token));
        if (cachedCatalog is not null)
        {
            LeaguesChanged?.Invoke(_catalog.VisibleLeagues(_showPrivateLeagues));
        }
    }

    /// <summary>Applies settings immediately; the caller decides when to persist them.</summary>
    public void Configure(AppSettings settings, bool backfill = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var scheduleBackfill = false;
        var scheduleLocalMaintenance = false;
        var leagueChanged = false;
        var privateLeagueVisibilityChanged = false;
        var showPrivateLeagues = false;
        var settingsPendingSave = false;
        var shouldScheduleBackfill = false;
        var economyStarted = false;
        var needsLocalMaintenance = false;
        lock (_sync)
        {
            var oldHistoryHours = _historyHours;
            var oldAutoRefresh = _autoRefresh;
            var oldSettingsPendingSave = _settingsPendingSave;
            _historyHours = NormalizeHistoryHours(settings.EconomyHistoryHours);
            var historyWindowChanged = _historyHours != oldHistoryHours;
            var historyExpanded = _historyHours > oldHistoryHours;
            var requestedLeague = settings.EconomyLeague?.Trim() ?? string.Empty;
            _useCurrentLeague = requestedLeague.Length == 0;
            var resolvedLeague = _useCurrentLeague ? _catalog.CurrentSoftcoreLeague()?.Id ?? _league : requestedLeague;
            leagueChanged = !string.Equals(_league, resolvedLeague, StringComparison.OrdinalIgnoreCase);
            _league = resolvedLeague;
            _contactEmail = settings.ContactEmail?.Trim() ?? string.Empty;
            UpdateUserAgent(_contactEmail);
            _autoRefresh = settings.AutoRefreshEconomy;
            privateLeagueVisibilityChanged = _showPrivateLeagues != settings.ShowPrivateLeagues;
            _showPrivateLeagues = settings.ShowPrivateLeagues;
            _settingsPendingSave = !backfill;

            if (historyExpanded || leagueChanged)
            {
                _needsCacheReload = true;
            }
            if (leagueChanged)
            {
                _digests.Clear();
                _unavailableHours.Clear();
            }
            if (historyWindowChanged)
            {
                _needsCachePrune = true;
                var latestClosedHour = LatestSafeClosedHour(DateTimeOffset.UtcNow);
                var oldestRetainedHour = latestClosedHour - (_historyHours - 1) * 3600L;
                foreach (var hour in _digests.Keys
                             .Where(hour => hour < oldestRetainedHour || hour > latestClosedHour)
                             .ToArray())
                {
                    _digests.Remove(hour);
                }
            }
            if (historyExpanded || historyWindowChanged || leagueChanged || oldAutoRefresh != _autoRefresh ||
                oldSettingsPendingSave != _settingsPendingSave)
            {
                _configurationVersion++;
            }
            if (historyExpanded || historyWindowChanged || leagueChanged)
            {
                _cacheSettingsVersion++;
            }

            showPrivateLeagues = _showPrivateLeagues;
            settingsPendingSave = _settingsPendingSave;
            shouldScheduleBackfill = backfill && _started && _autoRefresh;
            economyStarted = _started;
            needsLocalMaintenance = _needsCacheReload || (!_settingsPendingSave && _needsCachePrune);
        }

        scheduleBackfill = shouldScheduleBackfill && _userAgent.HasValidContactEmail;
        scheduleLocalMaintenance = economyStarted && !scheduleBackfill && needsLocalMaintenance;
        if (privateLeagueVisibilityChanged)
        {
            LeaguesChanged?.Invoke(_catalog.VisibleLeagues(showPrivateLeagues));
        }

        var status = !_userAgent.HasValidContactEmail
            ? ContactEmailRequiredMessage
            : leagueChanged
                ? "League changed; loading the selected league's local history."
                : settingsPendingSave
                    ? "Economy changes are applied locally; save settings to refresh or prune history."
                    : "League and history filters applied locally.";
        WakeBackgroundLoop();

        var snapshotWillBePublishedByWork = false;
        if (scheduleBackfill && _stop is { IsCancellationRequested: false } stop)
        {
            // Configure can be called from a Picker/property-change callback on the UI thread.
            // Task.Run is intentional: the async method can otherwise run synchronously through
            // cache parsing and snapshot derivation until its first incomplete await.
            _ = Task.Run(() => EnsureHistoryInBackgroundAsync(stop.Token), stop.Token);
            snapshotWillBePublishedByWork = true;
        }
        else if (scheduleLocalMaintenance && _stop is { IsCancellationRequested: false } maintenanceStop)
        {
            _ = Task.Run(() => ReloadCacheOnlyAsync(maintenanceStop.Token), maintenanceStop.Token);
            snapshotWillBePublishedByWork = true;
        }

        if (!snapshotWillBePublishedByWork)
        {
            // Snapshot derivation may revisit up to 168 cached digests; keep it off the caller's
            // thread even when the setting change does not schedule a reload or network sync.
            _ = Task.Run(() => PublishSnapshot(status));
        }
    }

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        await _historyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _iconCache.ClearAppCacheAsync(_store.ClearCache, cancellationToken).ConfigureAwait(false);
            lock (_publishSync)
            {
                EconomySnapshot empty;
                lock (_sync)
                {
                    _digests.Clear();
                    _unavailableHours.Clear();
                    _needsCacheReload = false;
                    _needsCachePrune = false;
                    _nextRefreshAt = null;
                    _haltedForRateLimit = false;
                    _completedInitialSync = false;
                    _snapshot = empty = new EconomySnapshot { League = _league, HistoryHours = _historyHours };
                }
                SnapshotChanged?.Invoke(empty);
            }
            WakeBackgroundLoop();
        }
        finally
        {
            _historyGate.Release();
        }
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        if (_stop is null || _stop.IsCancellationRequested)
        {
            return;
        }
        if (!_userAgent.HasValidContactEmail)
        {
            PublishSnapshot(ContactEmailRequiredMessage);
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
        lock (_sync) _haltedForRateLimit = false;
        await EnsureHistoryAndPublishAsync(linked.Token, allowPendingHistory: true).ConfigureAwait(false);
    }

    public double? GetChaosPrice(string craftingLabel)
    {
        var target = craftingLabel switch
        {
            "Chaos" => "Chaos Orb",
            "Alt" => "Orb of Alteration",
            "Aug" => "Orb of Augmentation",
            "Regal" => "Regal Orb",
            "Scour" => "Orb of Scouring",
            "Transmute" => "Orb of Transmutation",
            "Reforge" => "Harvest Reforge",
            "Resonator" => "Resonator",
            "Fossil" => "Fossil",
            _ => craftingLabel,
        };

        var snapshot = CurrentSnapshot;
        var exact = snapshot.Markets.FirstOrDefault(item =>
            item.IsTradedInLatestHour && item.Name.Equals(target, StringComparison.OrdinalIgnoreCase) && item.Chaos > 0)?.Chaos;
        if (exact is > 0)
        {
            return exact;
        }

        if (craftingLabel is "Fossil" or "Resonator")
        {
            var category = craftingLabel + "s";
            var representative = snapshot.Markets.Where(item => item.IsTradedInLatestHour &&
                    item.Category.Equals(category, StringComparison.OrdinalIgnoreCase) && item.Chaos > 0)
                .OrderByDescending(item => item.VolumeChaosPerHour)
                .FirstOrDefault();
            return representative?.Chaos;
        }

        return null;
    }

    public void Stop()
    {
        CancellationTokenSource? stop;
        lock (_sync)
        {
            stop = _stop;
            _stop = null;
        }
        try
        {
            stop?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task BackgroundLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            var catalogLoaded = false;
            while (!cancellationToken.IsCancellationRequested)
            {
                if (_userAgent.HasValidContactEmail && !catalogLoaded)
                {
                    await _catalog.LoadAsync(cancellationToken).ConfigureAwait(false);
                    bool showPrivateLeagues;
                    lock (_sync) showPrivateLeagues = _showPrivateLeagues;
                    LeaguesChanged?.Invoke(_catalog.VisibleLeagues(showPrivateLeagues));
                    catalogLoaded = true;

                    var current = _catalog.CurrentSoftcoreLeague();
                    var resolvedCurrentLeague = false;
                    var leagueChanged = false;
                    if (current is not null)
                    {
                        lock (_sync)
                        {
                            if (_useCurrentLeague || string.IsNullOrWhiteSpace(_league))
                            {
                                resolvedCurrentLeague = true;
                                leagueChanged = !string.Equals(_league, current.Id, StringComparison.OrdinalIgnoreCase);
                                _league = current.Id;
                            }
                        }
                    }
                    if (resolvedCurrentLeague)
                    {
                        DefaultLeagueResolved?.Invoke(current!.Id);
                        if (leagueChanged)
                        {
                            PublishSnapshot("Current softcore league resolved from GGG's public league list.");
                        }
                    }
                    if (!leagueChanged)
                    {
                        RefreshSnapshotAfterCatalogLoad();
                    }
                }

                var hasContactEmail = _userAgent.HasValidContactEmail;
                var now = DateTimeOffset.UtcNow;
                bool autoRefresh;
                bool haltedForRateLimit;
                bool settingsPendingSave;
                bool completedInitialSync;
                var retryAfterElapsed = false;
                lock (_sync)
                {
                    if (_haltedForRateLimit && _nextRefreshAt is { } retryAt && now >= retryAt)
                    {
                        _haltedForRateLimit = false;
                        _nextRefreshAt = null;
                        retryAfterElapsed = true;
                    }
                    autoRefresh = _autoRefresh;
                    haltedForRateLimit = _haltedForRateLimit;
                    settingsPendingSave = _settingsPendingSave;
                    completedInitialSync = _completedInitialSync;
                }
                var scheduled = GetScheduledRefreshTime();
                if (hasContactEmail && autoRefresh && !haltedForRateLimit &&
                    (!completedInitialSync || retryAfterElapsed || now >= scheduled) && !settingsPendingSave)
                {
                    await EnsureHistoryAndPublishAsync(cancellationToken).ConfigureAwait(false);
                    lock (_sync) _completedInitialSync = true;
                }
                else
                {
                    // Re-emit the immutable data once a minute so the "updated N min ago" labels
                    // remain truthful. With no saved contact email, this is the only work the
                    // Economy loop does; all HTTP/catalog loading stays gated above.
                    SnapshotChanged?.Invoke(CurrentSnapshot);
                }

                var waitUntil = GetScheduledRefreshTime();
                var nextAgeTick = DateTimeOffset.UtcNow.AddMinutes(1);
                if (waitUntil > DateTimeOffset.UtcNow && waitUntil < nextAgeTick)
                {
                    nextAgeTick = waitUntil;
                }

                var delayDuration = nextAgeTick - DateTimeOffset.UtcNow;
                if (delayDuration < TimeSpan.FromSeconds(1)) delayDuration = TimeSpan.FromSeconds(1);
                await _wakeSignal.WaitAsync(delayDuration, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SetStatus("Economy refresh stopped: " + ex.Message);
        }
    }

    private async Task EnsureHistoryInBackgroundAsync(CancellationToken cancellationToken)
    {
        try
        {
            await EnsureHistoryAndPublishAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task EnsureHistoryAndPublishAsync(CancellationToken cancellationToken, bool allowPendingHistory = false)
    {
        try
        {
            await _historyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            while (true)
            {
                bool reloadCache;
                int cacheHistoryHours;
                long cacheVersion;
                lock (_sync)
                {
                    reloadCache = _needsCacheReload;
                    cacheHistoryHours = _historyHours;
                    cacheVersion = _cacheSettingsVersion;
                }
                if (!reloadCache)
                {
                    break;
                }

                LoadRawDigests(cacheHistoryHours);
                lock (_sync)
                {
                    if (_cacheSettingsVersion == cacheVersion)
                    {
                        _needsCacheReload = false;
                        break;
                    }
                }
            }

            string league;
            int historyHours;
            long configurationVersion;
            bool settingsPendingSave;
            lock (_sync)
            {
                league = _league;
                historyHours = _historyHours;
                configurationVersion = _configurationVersion;
                settingsPendingSave = _settingsPendingSave;
            }
            if (settingsPendingSave && !allowPendingHistory)
            {
                PublishSnapshot("Economy changes are applied locally; save settings before refreshing history.");
                return;
            }
            if (!_userAgent.HasValidContactEmail)
            {
                PublishSnapshot(ContactEmailRequiredMessage);
                return;
            }

            if (league.Length == 0)
            {
                var current = _catalog.CurrentSoftcoreLeague();
                if (current is not null)
                {
                    lock (_sync)
                    {
                        _league = current.Id;
                        league = _league;
                        _configurationVersion++;
                        configurationVersion = _configurationVersion;
                    }
                    DefaultLeagueResolved?.Invoke(current.Id);
                }
            }
            if (league.Length == 0)
            {
                PublishSnapshot("League list is not available yet; saved data is kept.");
                return;
            }

            var targetHour = LatestSafeClosedHour(DateTimeOffset.UtcNow);
            var firstHour = targetHour - (Math.Max(1, historyHours) - 1) * 3600L;
            var total = Math.Max(1, historyHours);
            var completed = 0;
            var madeRequest = false;
            var lastError = string.Empty;
            var configurationChanged = false;

            for (var hour = firstHour; hour <= targetHour; hour += 3600)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_sync)
                {
                    if (_configurationVersion != configurationVersion)
                    {
                        configurationChanged = true;
                        break;
                    }
                }
                completed++;
                bool isCached;
                bool unavailable;
                lock (_sync)
                {
                    isCached = _digests.ContainsKey(hour);
                    unavailable = _unavailableHours.Contains(hour);
                }
                if (isCached || unavailable)
                {
                    continue;
                }

                SetStatus($"Loading Faustus history · {completed}/{total} hours");
                var result = await _source.FetchHourAsync(hour, cancellationToken).ConfigureAwait(false);
                madeRequest = true;
                if (result.Success && result.Digest is not null && result.RawJson is not null)
                {
                    _store.SaveRawEconomyDigest(hour, result.RawJson);
                    lock (_sync) _digests[hour] = result.Digest;
                    if (result.Digest.NextChangeId > 0)
                    {
                        var state = _store.LoadEconomyState();
                        state.LastHour = result.Digest.Hour;
                        state.NextChangeId = result.Digest.NextChangeId;
                        state.League = league;
                        state.HistoryHours = historyHours;
                        state.Realm = "pc";
                        _store.SaveEconomyState(state);
                    }

                    if (result.ExactNextRefreshUtc is { } exact && exact > DateTimeOffset.UtcNow)
                    {
                        lock (_sync) _nextRefreshAt = exact;
                    }
                }
                else if (result.StatusCode == HttpStatusCode.NotFound)
                {
                    // A missing closed hour is remembered for this run. In particular, never poll
                    // the current hour: GGG counts a 404 as an invalid request.
                    lock (_sync) _unavailableHours.Add(hour);
                    lastError = "This closed-hour digest is not available yet; it will not be polled again this run.";
                    if (result.ExactNextRefreshUtc is { } exact && exact > DateTimeOffset.UtcNow)
                    {
                        lock (_sync) _nextRefreshAt = exact;
                    }
                }
                else
                {
                    lastError = result.Error.Length > 0 ? result.Error : $"Faustus request failed: {(int)result.StatusCode}.";
                    if (result.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        lock (_sync)
                        {
                            _haltedForRateLimit = true;
                            _nextRefreshAt = result.RetryAfterUtc ?? NextHourlyRefresh(DateTimeOffset.UtcNow);
                        }
                        break;
                    }

                    if ((int)result.StatusCode is >= 400 and < 500)
                    {
                        // All 4xx responses contribute to GGG's invalid-request threshold. Do not
                        // retry a bad hour or rapidly walk the same failure again.
                        lock (_sync) _unavailableHours.Add(hour);
                    }
                    break;
                }

                lock (_sync)
                {
                    configurationChanged = _configurationVersion != configurationVersion;
                }
                if (configurationChanged)
                {
                    break;
                }
                if (hour < targetHour)
                {
                    await Task.Delay(RequestSpacing, cancellationToken).ConfigureAwait(false);
                }
            }

            var latest = LatestSafeClosedHour(DateTimeOffset.UtcNow);
            bool hasDigests;
            lock (_sync)
            {
                if (!_settingsPendingSave)
                {
                    var activeHistoryHours = _historyHours;
                    var oldest = latest - (Math.Max(1, activeHistoryHours) - 1) * 3600L;
                    _store.PruneEconomyHours(latest, activeHistoryHours);
                    foreach (var hour in _digests.Keys.Where(hour => hour < oldest).ToArray()) _digests.Remove(hour);
                    _needsCachePrune = false;
                }
                hasDigests = _digests.Count > 0;
            }
            if (madeRequest && lastError.Length == 0)
            {
                var refreshCompletedAt = DateTimeOffset.UtcNow;
                lock (_sync)
                {
                    if (_nextRefreshAt is not { } scheduledAt || scheduledAt <= refreshCompletedAt)
                    {
                        _nextRefreshAt = NextHourlyRefresh(refreshCompletedAt);
                    }
                }
            }

            PublishSnapshot(lastError.Length > 0 ? lastError :
                hasDigests ? "Faustus history is ready." : "No closed-hour digest is cached yet.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus("Economy data unavailable; showing the last saved snapshot. " + ex.Message);
        }
        finally
        {
            _historyGate.Release();
        }
    }

    private async Task ReloadCacheOnlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _historyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var changed = false;
            while (true)
            {
                bool reloadCache;
                bool pruneCache;
                int historyHours;
                long settingsVersion;
                lock (_sync)
                {
                    reloadCache = _needsCacheReload;
                    pruneCache = _needsCachePrune && !_settingsPendingSave;
                    historyHours = _historyHours;
                    settingsVersion = _cacheSettingsVersion;
                }
                if (!reloadCache && !pruneCache)
                {
                    break;
                }

                if (reloadCache)
                {
                    LoadRawDigests(historyHours);
                }

                var retry = false;
                lock (_sync)
                {
                    if (settingsVersion != _cacheSettingsVersion)
                    {
                        retry = true;
                    }
                    else
                    {
                        if (reloadCache) _needsCacheReload = false;
                        if (pruneCache && !_settingsPendingSave)
                        {
                            var latest = LatestSafeClosedHour(DateTimeOffset.UtcNow);
                            var oldest = latest - (Math.Max(1, _historyHours) - 1) * 3600L;
                            _store.PruneEconomyHours(latest, _historyHours);
                            foreach (var hour in _digests.Keys.Where(hour => hour < oldest).ToArray()) _digests.Remove(hour);
                            _needsCachePrune = false;
                        }
                        changed |= reloadCache || pruneCache;
                    }
                }
                if (!retry)
                {
                    break;
                }
            }

            if (changed)
            {
                bool settingsPendingSave;
                lock (_sync) settingsPendingSave = _settingsPendingSave;
                PublishSnapshot(settingsPendingSave
                    ? "Saved hourly history loaded locally; save settings to refresh or prune it."
                    : "Saved hourly history loaded from JSON.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus("Could not update the local Economy cache. " + ex.Message);
        }
        finally
        {
            _historyGate.Release();
        }
    }

    private void LoadRawDigests(int historyHours)
    {
        var latestClosedHour = LatestSafeClosedHour(DateTimeOffset.UtcNow);
        var oldestRetainedHour = latestClosedHour - (Math.Max(1, historyHours) - 1) * 3600L;
        foreach (var hour in _store.ListRawEconomyHours()
                     .Where(hour => hour >= oldestRetainedHour && hour <= latestClosedHour))
        {
            var bytes = _store.LoadRawEconomyDigest(hour);
            if (bytes is null) continue;
            try
            {
                var fetchedAt = _store.RawEconomyDigestFetchedAt(hour) ?? DateTimeOffset.UtcNow;
                var digest = CurrencyExchangeParser.Parse(bytes, hour, fetchedAt);
                lock (_sync) _digests[hour] = digest;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or FormatException)
            {
                _store.AppendLog("economy", $"Ignored unreadable raw digest {hour}: {ex.Message}");
            }
        }

        lock (_sync)
        {
            var latest = LatestSafeClosedHour(DateTimeOffset.UtcNow);
            var oldest = latest - (Math.Max(1, _historyHours) - 1) * 3600L;
            foreach (var hour in _digests.Keys.Where(hour => hour < oldest || hour > latest).ToArray())
            {
                _digests.Remove(hour);
            }
        }
    }

    private void RefreshSnapshotAfterCatalogLoad()
    {
        bool hasDigests;
        lock (_sync) hasDigests = _digests.Count > 0;
        if (hasDigests)
        {
            PublishSnapshot(CurrentSnapshot.Status);
            return;
        }

        lock (_publishSync)
        {
            var snapshot = EconomyAnalyzer.RefreshImageUris(CurrentSnapshot, _catalog);
            lock (_sync) _snapshot = snapshot;
            try
            {
                _store.SaveEconomySnapshot(snapshot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The refreshed in-memory snapshot is still usable if the cache folder is read-only.
            }
            SnapshotChanged?.Invoke(snapshot);
        }
    }

    private void PublishSnapshot(string status)
    {
        lock (_publishSync)
        {
            string league;
            int hours;
            CurrencyExchangeDigest[] data;
            DateTimeOffset? nextRefresh;
            lock (_sync)
            {
                league = _league;
                hours = _historyHours;
                data = _digests.Values.ToArray();
                nextRefresh = _nextRefreshAt;
            }
            EconomySnapshot snapshot;
            if (league.Length > 0)
            {
                snapshot = EconomyAnalyzer.BuildSnapshot(data, _catalog, league, hours, nextRefresh, status);
            }
            else
            {
                snapshot = new EconomySnapshot { HistoryHours = hours, Status = status, NextRefreshAt = nextRefresh };
            }

            lock (_sync) _snapshot = snapshot;
            try
            {
                _store.SaveEconomySnapshot(snapshot);
                var state = _store.LoadEconomyState();
                state.League = league;
                state.HistoryHours = hours;
                state.NextRefreshAt = nextRefresh;
                _store.SaveEconomyState(state);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _store.AppendLog("economy", "Could not persist derived snapshot: " + ex.Message);
            }

            SnapshotChanged?.Invoke(snapshot);
        }
    }

    private void SetStatus(string status)
    {
        lock (_publishSync)
        {
            var current = CurrentSnapshot;
            DateTimeOffset? nextRefresh;
            lock (_sync) nextRefresh = _nextRefreshAt;
            var snapshot = new EconomySnapshot
            {
                League = current.League,
                LeagueName = current.LeagueName,
                HistoryHours = current.HistoryHours,
                LatestHour = current.LatestHour,
                FetchedAt = current.FetchedAt,
                NextRefreshAt = nextRefresh,
                DivineInChaos = current.DivineInChaos,
                Markets = current.Markets,
                DivinationCardFlips = current.DivinationCardFlips,
                SpreadFlips = current.SpreadFlips,
                Status = status,
            };
            lock (_sync) _snapshot = snapshot;
            SnapshotChanged?.Invoke(snapshot);
        }
    }

    private DateTimeOffset GetScheduledRefreshTime()
    {
        bool autoRefresh;
        DateTimeOffset? nextRefresh;
        lock (_sync)
        {
            autoRefresh = _autoRefresh;
            nextRefresh = _nextRefreshAt;
        }
        if (!autoRefresh)
        {
            return DateTimeOffset.UtcNow.AddDays(1);
        }

        if (nextRefresh is { } exact && exact > DateTimeOffset.UtcNow)
        {
            return exact;
        }

        return NextHourlyRefresh(DateTimeOffset.UtcNow);
    }

    private static long LatestSafeClosedHour(DateTimeOffset now)
    {
        var currentHour = now.ToUnixTimeSeconds() / 3600 * 3600;
        var currentBoundary = DateTimeOffset.FromUnixTimeSeconds(currentHour);
        var afterGrace = now >= currentBoundary + RefreshGrace;
        return currentHour - (afterGrace ? 3600 : 7200);
    }

    private static DateTimeOffset NextHourlyRefresh(DateTimeOffset now)
    {
        var currentHour = now.ToUnixTimeSeconds() / 3600 * 3600;
        var currentBoundary = DateTimeOffset.FromUnixTimeSeconds(currentHour);
        var currentDue = currentBoundary + RefreshGrace;
        return now < currentDue ? currentDue : currentDue.AddHours(1);
    }

    private static int NormalizeHistoryHours(int hours) => hours >= 168 ? 168 : 24;

    private void UpdateUserAgent(string contact) => _userAgent.UpdateContact(contact);

    private void WakeBackgroundLoop()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0) _wakeSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
