# Faustus Currency Exchange — Economy design (approved)

**Status:** approved 2026-12-16. Faustus-only v1. No trade-site calls in v1.
**Scope:** full Faustus volume (all stackables), 2 subtabs (Market + Flips), 24h history
default (7d via Settings), league from Settings (default current softcore), JSON economy data plus
a durable icon-file cache, per-policy header-driven limiter, `!` badge for trade-dependent data.

This document is the contract for implementation. It does not contain code.

---

## 0. Locked decisions

| # | Decision |
|---|---|
| Scope | Full Faustus volume (all stackables); no special label or sort priority for crafting currencies. |
| Subtabs | Economy → Market + Flips (2). Flips → Divination Cards + Spread (2). 6-Link/Vendor/Harvest greyed with `!` until trade search arrives. |
| `!` | Badge next to value. `!` = needs trade search, not requested yet. `—` = no price available. A Market row that did not trade in the latest closed hour shows its last known price with a `STALE` marker. |
| League | Settings picker, default = current softcore (resolved from `category.current`, never hardcoded). |
| Refresh | Hour boundary + 5–10 min grace, but use header time if GGG ever sends one (parse headers first, fallback to grace). |
| Limiter | Per-policy, header-driven trackers. One `HttpClient`, one tracker per policy. |
| Storage | Faustus digests/catalog/prices are JSON; trusted CDN icon bytes are disk-cached. No SQLite. 24h default, Settings pill to extend to 7 days. |
| UA contact | A valid email must be saved in Settings before any Economy HTTP requests; otherwise remain offline and show a warning. |
| Value display | Divine top / chaos bottom; Market defaults to Value, high-to-low. |
| History | 24h now, 7d via Settings. |

## 1. Architecture (fits MVVM + partials)

```
MauiProgram.cs (DI)
├── HttpClient (singleton, SocketsHttpHandler, gzip, pooled)
├── CurrencyCatalog (singleton — static data mapping)
├── RateLimitTracker (singleton — per-policy, header-driven)
├── IconImageCache (singleton — lazy, URL-hashed CDN icon files)
├── EconomyService (singleton — background refresh, JSON cache, derivation)
└── MainViewModel (singleton, existing)
    └── MainViewModel.Economy.cs (new partial — Market/Flips state + commands)
```

- `EconomyService` owns Faustus API access, JSON history and price derivation; `IconImageCache`
  owns lazy CDN icon downloads and persistent files. `MainViewModel.Economy.cs` only binds to the
  Economy service (same pattern as `.Clusters.cs`, `.Eyes.cs`, `.Meta.cs`).
- `IEconomySource` interface behind `EconomyService`: v1 = `CurrencyExchangeSource`
  (CDN). Later = `TradeSearchSource`. ViewModel binds to the interface.
- `AppStore` owns `economy/` JSON data and `icons/` URL-hash files. `GetCacheSizeBytes` counts both;
  the Settings `ClearCache` action clears both along with diagnostics and logs.
- `AppSettings` extended (see §7). `SampleData` stays as offline/demo fallback.
- `CraftingMath` looks up live chaos equivalents from `EconomyService`, falls back
  to `CurrencyPrices` constants when offline/sample. Odds math untouched.

## 2. File layout (under `AppStore` root)

```
%LOCALAPPDATA%/forever-exiled/
  economy/
    raw/{hour}.json.gz      # immutable raw digests, gzipped on disk (1/hour)
    catalog.json            # static mapping + leagues list
    prices.json             # derived chaos equivalents + volumes + sparklines
    state.json              # last fetched hour, next_change_id, league, realm, historyHours
  icons/
    {sha256-of-url}.img     # lazily downloaded trusted CDN icon; reused from disk
```

- Startup reads `prices.json` instantly (offline-first). Background refresh fills gaps.
- Atomic writes (`.tmp` then move) so a crash never corrupts `prices.json`.
- Icon requests are lazy and URL-keyed: `CachedIcon` supplies a stream from `icons/{sha256(url)}.img`
  after the first successful CDN download. Simultaneous misses for one URL share one request; failed
  downloads are not cached. The Economy header tooltip distinguishes cached Market rows from unique
  icon URLs and counts local files, not decoded/rendered images. The user-facing `ClearCache` action
  removes `economy/` and `icons/`.
- Single writer (`EconomyService`), `CancellationToken` on window close.
- Pruning: raw + derived older than `EconomyHistoryHours` deleted.
  24h ≈ 1.5 MB gzipped; 7d ≈ 11 MB. Icon files persist until `ClearCache` or app-data removal.

### `catalog.json` (small, refreshed rarely)

```json
{
  "updatedAt": "2026-12-16T10:00:00Z",
  "leagues": [{ "id": "Covens", "name": "Covens", "current": true }],
  "currencies": [
    { "metadata": "Metadata/Items/Currency/CurrencyChaosOrb",
      "tradeId": "chaos", "name": "Chaos Orb",
      "image": "/image/Art/2DItems/Currency/CurrencyChaosOrb.png?v=...",
      "category": "Currency" }
  ],
  "divCards": [
    { "metadata": "Metadata/Items/DivinationCards/DivinationCardSuccorOfTheSinless",
      "tradeId": "succor-of-the-sinless", "name": "Succor of the Sinless",
      "stackSize": 6, "reward": "Bottled Faith", "rewardTradeId": "bottled-faith",
      "rewardCategory": "UniqueFlask" }
  ]
}
```

Source: `trade/data/static` (unlimited) + `trade/data/items` for div-card rewards +
verified override table for top ~20 cards.

### `prices.json` (derived, UI reads this)

```json
{
  "league": "Covens",
  "hour": 1765872000,
  "hourStartUtc": "2026-12-16T10:00:00Z",
  "fetchedAt": "2026-12-16T10:06:00Z",
  "divineInChaos": 240.9,
  "currencies": [
    { "metadata": ".../CurrencyChaosOrb", "name": "Chaos Orb",
      "chaos": 1.0, "divine": 0.00415, "volumeChaosPerHour": 5200000,
      "sparkline": [1.0, 1.0, 1.0], "change24hPct": 0.0,
      "needsTradeSearch": false }
  ],
  "flips": { "spread": [], "divCards": [] }
}
```

`sparkline` = 24 hourly chaos equivalents (168 in 7d mode). `flips` precomputed hourly.

### `state.json`

```json
{ "lastHour": 1765872000, "nextChangeId": 1765875600,
  "league": "Covens", "realm": "pc", "historyHours": 24 }
```

## 3. Data flow

Every Economy network source is gated by a valid email explicitly saved in Settings. With no valid
saved email, keep the local cache available, show the warning in the Economy header, and make no
Economy HTTP requests.

| Moment | Action |
|---|---|
| Startup | Read `prices.json` and local catalog/state → publish cached data. Only with a valid saved email, refresh catalog and compute missing closed hours. |
| Hourly tick | With a valid saved email, at HH:05–HH:10 UTC fetch the hour that just closed (1 call). If headers give exact next-refresh, use it. Never fetch current hour. |
| Backfill | With a valid saved email, missing closed hours paced 1/sec with progress + cancel. 24h = 24 calls. 24h→7d = 144 extra once. |
| League change | Re-filter locally + re-run flips. No refetch. |
| History change | 24h→7d: backfill. 7d→24h: prune. |
| Offline/error | Keep showing last `prices.json` with hour + age. Never spin. |
| 429/404 | 429: stop, wait `Retry-After` + state, show busy. 404: hour not closed — back off to next boundary+grace. |

## 4. Price derivation (local)

1. Filter digest markets to `league == Settings.EconomyLeague` (case-insensitive,
   private leagues hidden unless toggled).
2. Per-market average: `avg = volume_traded[B] / volume_traded[A]`. Ignore zero-volume.
3. Hub graph: nodes = currencies, edges = markets with `avg`. BFS from chaos
   (primary hub) to all reachable. Prefer direct `X|chaos`, fallback `X|divine` cross.
4. Hourly chaos equivalent = BFS price. 24h series = median of hourly averages.
   `change24hPct` = (latest − 24h-ago) / 24h-ago.
5. Market rows cover every item with traded volume in the retained league digests,
   including items outside the Chaos-connected graph. Rows with older history but no trade
   in the latest closed hour show the last known price with a `STALE` marker and `—` for
   volume. Rows with no Chaos conversion path anywhere in retained history remain `—` and
   explain why.
6. Volume c/h = chaos volume that hour (converted via hub if vs divine/exalted).
   Spread = `(highest − lowest) / avg` (detail view).
7. Icons: hot-link `https://web.poecdn.com/image/...`, fallback placeholder offline.

## 5. Flip detection (local, 0 extra requests)

- **Spread:** in-pair `lowest_ratio` vs `highest_ratio` per market. Volume-percentile filter
  (90th percentile, absolute floor 20), 2-hour persistence, 2% threshold, and `high/low > 3` exclusion.
- **Divination Cards:** `setCost = stackSize × cardChaos` (Faustus, local).
  `revenue = !`, `profit/margin/confidence = !`. Missing card market → `—`.
- **Odd trades:** zero/near-zero stock both sides + huge transfer → "Instant", never ranked.
- Precomputed into `prices.json` hourly. UI only renders.

## 6. UI (screenshots, Faustus + 24h)

**EconomyView.xaml** (new, following `WatchersEyeView`/`SettingsView`), `MainPage.xaml`
`IsVisible` binding, remove SOON badge, `PlannedCopy` entry removed.

- **Market:** header (`Market` + `1 Divine Orb = X chaos · Prices updated Y min ago
  (hour HH:00 UTC)` + subtitle *"Faustus hourly history (not live)…"* + warning banner),
  left rail (`Filter categories` + Faustus categories with counts, Equipment greyed with `!`),
  main table (`Item | 24h sparkline+% | Value (divine top/chaos bottom) | Volume c/h + bars`,
  `Filter Currency` search). All currencies follow the selected Value/Volume/Change sort.
  `CollectionView` virtualization, debounced search, and sort by Value/Volume/Change.
- **Flips:** header + warning banner, sub-subtabs (Divination Cards / Spread),
  filters (`All/Uniques/Currency/Other` for div cards), table
  (`Item+count | Cost | Revenue | Profit | Margin | Confidence` + expand chevron).
  Both subtabs carry the same Market-style sort pills: cards sort by Profit, Margin or
  Volume; spreads sort by Range, Seen or Volume. Div-card Revenue/Profit/Margin/Confidence
  show **`!` badge**.
- **Sparklines:** custom `SparklineView : View` using `Microsoft.Maui.Graphics`
  (built-in, no new dependency) — line + fill, green/red by change. Volume bars:
  simple `BoxView` stack.
- **Footer:** `FooterCountsText` extended with data hour + age. `StatusMessage` for busy/offline.

## 7. Settings additions (General pane, new "Economy" card)

| Row | Control | Default |
|---|---|---|
| League | Picker (dropdown from leagues endpoint, cached) | Current softcore |
| History | Pills `24h / 7d` | 24h |
| Contact email | Entry | Required before requests; blank/invalid = cache-only with a warning |
| Auto-refresh | Toggle | On |
| Show private leagues | Toggle | Off |

`AppSettings.ContactEmail` is stored in `settings.json` when the user presses Save. A valid
email builds the identifying header:

```
User-Agent: OAuth ForeverExiled/1.0.0 (contact: {ContactEmail})
```

The address is sent only in HTTPS request headers to GGG. Blank or invalid email means the app
makes no Economy network requests; cached data remains available and the Economy view shows
"Enter your email in setting to get Economy data updates". There is no repository-URL fallback.

## 8. Request budget + anti-ban checklist

| Source | Calls | Notes |
|---|---|---|
| Currency-exchange digest | 1/hour steady, 24 once for backfill | CDN, no headers today, self-throttle |
| `trade/data/static` + `items` | 1–2 per patch | No limits, download and keep |
| Leagues endpoint | 1 per session | Cached in `catalog.json` |
| Trade search/fetch/exchange | 0 in v1 | Phase 3, header-driven limiter ready |

Checklist: single `HttpClient` · per-policy trackers · parse headers every response ·
pre-emptive wait (stay 1 under) · 429 = stop + busy UI · never poll current hour ·
validate before send (later) · dedupe + 5-min cache (later) · UA + attribution ·
signed-out (no `POESESSID`).

## 9. Testing

- Mock `HttpMessageHandler` for digest parsing, hub BFS, flip detection, `!`/`—` logic.
- Header-parsing tests (odd/missing headers, 429 + `Retry-After`, state restrictions).
- Cache tests: atomic writes, pruning, league switch without refetch, offline startup.
- Live check: 1 hour fetched, 24h backfill paced, no 429/404 storm.

## 10. Implementation phases

1. **Market** (services + cache + Market subtab + Settings Economy card).
2. **Flips** (Spread + Divination Cards with `!`).
3. **Crafting pin** (live `CraftRouteItem` costs from `EconomyService`).

## Appendix — sources

- GGG Currency Exchange reference (Public API, hourly digests, `next_change_id`,
  historical only): `https://www.pathofexile.com/developer/docs/reference`
- GGG rate-limit headers + invalid-request threshold + UA format:
  `https://www.pathofexile.com/developer/docs`
- `service:cxapi` public note: `https://www.pathofexile.com/developer/docs/authorization`
- Digest field semantics + size + 404 behavior (verified live):
  `https://github.com/STEPAN-BANDERA/economy-bubble/blob/main/docs/exchange-api.md`
- PoeStash div-card flips (set cost vs reward, 60-min refresh):
  `https://www.poestash.com/poe1/earn/flips/div-cards`
- Bottled Faith = 6× Succor of the Sinless:
  `https://www.poewiki.net/wiki/Succor_of_the_Sinless`
- Div cards tradeable via Faustus (gold 15–1,850):
  `https://www.poewiki.net/wiki/Currency_exchange_market`
- Current league `Covens` (`category.current`): `https://api.pathofexile.com/leagues?type=main`
