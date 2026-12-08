# poe.ninja PoE 1 builds API — as used by Forever Exiled

poe.ninja publishes no builds API. The app uses the same internal endpoints as the site.
This note records exactly what was verified, so the parsers can be repaired quickly when
poe.ninja changes something.

Everything here was cross-checked against independent open-source clients
(`cyrushadavi1/poe-league-tools`, `srhinos/poe-cli`, `jpitty03/cluster-jewel-research`,
`JCouce/poe-assistant`) and against poe.ninja's own client bundle. All requests are plain `GET`s with a descriptive
`User-Agent`.

---

## 1. `GET /poe1/api/data/index-state` → JSON

The league catalogue. `snapshotVersions` drives everything else: every builds request is
pinned to one `version` hash, and it rotates whenever poe.ninja re-snapshots.

```json
{
  "economyLeagues": [{ "name": "Allflame", "url": "allflame", "displayName": "Allflame" }],
  "buildLeagues":   [{ "name": "Allflame", "url": "allflame" }],
  "snapshotVersions": [
    {
      "url": "allflame",
      "type": "exp",
      "name": "Allflame",
      "snapshotName": "allflame",
      "version": "1550-20261107-08766",
      "timeMachineLabels": ["week-1", "day-1", "hour-6"],
      "passiveTree": "PassiveTree-3.29",
      "atlasTree": "AtlasTree-3.29"
    }
  ]
}
```

* Only `type == "exp"` entries are used (PoE 1 ladder). `depthsolo` is a separate bucket.
* `snapshotName` is the value of the `overview` query parameter everywhere else; it is
  **not** always the URL slug (`allflamehc` → `hardcore-allflame`).

## 2. `GET /poe1/api/builds/{version}/search?overview={snapshotName}&type=exp`

Returns `application/x-protobuf`. It ignores `Accept: application/json`.

Optional filters (all optional, all repeatable-ish in practice):
`skills`, `class`, `items`, `keypassives`, `masteries`, `anointed`, `weaponmode`, `bandit`,
`pantheon`, `min-cjewels`, `timemachine`, `heatmap`, `atlasheatmap`.

Decoded shape (field numbers are wire-level):

```
NinjaSearchResult   { 1: SearchResult result }

SearchResult        { 1: int32 total
                      2: repeated Dimension
                      6: repeated DictionaryRef
                     12: repeated Column }

Dimension           { 1: string id             e.g. "skills", "class", "items"
                      2: string dictionaryId   e.g. "gem", "class"
                      3: repeated { 1: int32 key, 2: int32 count } }

DictionaryRef       { 1: string id, 2: string hash }

Column              {  1: string name          e.g. "name", "class", "level",
                                                  "dps.total", "skills", "cjewels"
                       6: packed varints       numeric values, one per row
                       7: repeated string      string values, one per row
                       8: packed varints       boolean columns
                      11: string dictionaryId  numeric values index this dictionary
                      13: int32 rows }
```

Notes that cost real debugging time:

* The **same response** carries both the aggregate buckets (field 2) and the ladder rows
  (field 12) — one request gives popularity *and* DPS.
* Rows are **capped at 100** per query. To see more, partition by `class` and merge.
* A column is *either* strings (7) *or* numbers (6/8), never both.
* proto3 omits zeroes, so a missing `key` means index 0.
* `dps.total` arrives as a **string** (`"425.0M"`), not a number.
* Column names drift between seasons — match candidates (`dps` | `dps.total`,
  `class` | `className`, …) rather than exact names.

### The aggregate buckets are poe.ninja's own card data

The same response carries, beside the ladder rows, one bucket per thing the site's filter
panel can filter by — class, main skill, weapon mode, and the passives a build allocates. A
bucket is `{ id, dictionaryId, [{key, count}] }`: the counts are the site's, taken over
**every build the query matched**, not over the hundred rows a page returns. That is where
the "most used notables" card on a skill's page comes from — the site is not opening one
character per row to draw it, and neither does this app.

* Which bucket holds passives is the site's to rename. The app finds it rather than
  hard-coding an id: it resolves every bucket through its dictionary and keeps the one whose
  entries are names the cluster-jewel mod tables know. A bucket that matches fewer than three
  of them is not the passives bucket — the class and skill buckets match none.
* Passive entries sometimes arrive as `[affliction_notable_x]Name`, the same markup the
  character pages carry, so they are put through `ClusterJewelParser.ReadableName` before
  they are matched.
* A search filtered by `skills=` is therefore a *whole-gem* census: `total` is every build of
  that gem in the league, and the bucket's counts are how many of them run each notable. No
  extra request is needed during a sync — the per-skill grading pass already makes exactly that
  query. A snapshot that predates the pass (or one synced in quick mode, which groups a single
  ladder page) has none, so the app repeats that one query the first time such a gem is picked:
  one request, on the pacer, cached in the snapshot afterwards.
* The counts carry no size. Which size a notable was rolled on is not part of the aggregate,
  so a surface that has to answer a size chip asks the mod tables (`NotableWeights.SizesFor`).
* Names inside a passives bucket are not guaranteed to be the item text. The same node can arrive
  as `Storm Drinker`, `storm_drinker`, `StormDrinker` or `affliction_notable_storm_drinker`, so
  `LadderNotables.Displayable` reduces all four to the first form and `NotableWeights.Knows`
  compares case- and separator-insensitively as a second net.
* The builds **page** is the primary source for the notable ranking, not this API. A search is
  pinned to a version hash, poe.ninja retires it on every re-snapshot, and a retired hash answers
  404 — so a snapshot more than a day old can never read its own census through this route.
  `poe1/builds/{league}?skills={gem}&sort=dps` is server-rendered, carries the same table the site
  shows, and needs no version. `NotablesPageScraper` reads it off the notable names; when the table
  is only there after a size is chosen, the page's own cluster links say how that is spelled.
* Every on-demand read writes what the response *did* contain —
  `diagnostics/<stamp>-ladder-notables-<gem>.txt` (one line per bucket: id, dictionary, entry
  count, how many were recognised, the first few names, and the verdict) — and a response with
  nothing usable in it is dumped raw beside that file. That file
  is the only way to tell "the site sent no passives for this query" from "the parser lost the
  bucket's dictionary", and the card says where to find it.

## 3. `GET /poe1/api/builds/dictionary/{hash}` → protobuf or NDIC

Categorical columns store indexes into a shared string table named by the hash in field 6.
Current snapshots wrap the table in a custom container:

```
"NDIC" | u32 version | u32 reserved | u32 count | u64 hash |
u32 (=16) | u32 blocks | u32 count | u64 (0)
(blocks-1) × { u32 offset, u32 size }      ancillary blocks, not read
count × u8 length
concatenated UTF-8 bytes
```

The header is exactly 44 bytes (little-endian). Older snapshots return a plain protobuf
message (`1: id`, `2: repeated value`) — the decoder falls back to that.

## 4. `GET /poe1/api/builds/{version}/character?account=&name=&overview=&type=`

Returns JSON for one character. This endpoint is **aggressively rate-limited**; the
`Retry-After` penalty escalates with repeat offences.

Relevant fields:

```jsonc
{
  "account": "…", "name": "…", "class": "Juggernaut", "league": "Allflame", "level": 100,
  "defensiveStats": { "life": 5400, "energyShield": 120 },
  "skills":  [{ "name": "Molten Strike of the Zenith", "isSelected": true }],
  "jewels":  [{ "itemData": { "typeLine": "Large Cluster Jewel", "enchantMods": [...],
                              "explicitMods": [...], "fracturedMods": [...] } }],
  "clusterJewels": [ /* same item shape, sometimes wrapped in itemData */ ],
  "items":   [ /* everything equipped or in the inventory */ ]
}
```

Cluster jewels appear in **any** of `clusterJewels[]`, `jewels[].itemData` and `items[]`,
sometimes wrapped in `itemData`, so all shapes are probed and de-duplicated.

`overview`/`type` pairing has differed between snapshots: the client tries
`snapshotName + exp` first and falls back to `leagueSlug + 0`, remembering whichever the
server accepted for the rest of the session.

### Cluster jewel mod text

| where | text | meaning in the app |
|---|---|---|
| enchant | `Adds 4 Passive Skills` | `Passives` |
| enchant | `3 Added Passive Skills are Jewel Sockets` | `JewelSockets` |
| enchant | `Added Small Passive Skills grant: 10% increased Projectile Damage` | `GrantType` (cluster type) |
| explicit / fractured | `1 Added Passive Skill is Eye to Eye` | `Notables` |
| explicit / fractured | `Added Small Passive Skills have 35% increased Effect` | `EffectPercent` |
| explicit / fractured | `Added Small Passive Skills also grant: +5 to Maximum Life` | `SmallGrants` |

Combination identity = `size + " + ".join(sorted(notables))`.

### Watcher's Eye mod text

The unique Prismatic Jewel is **not in any of these payloads**. A character page renders it as an
item tile like the rest and keeps its modifiers in a hover tooltip that no document carries, so the
app reads it the way a person would: the browser reader hovers **every tile under a tooltip
trigger** (`[data-tooltip-trigger] img`, plus any image whose alt names a jewel), jewels first,
copies each tooltip's text into a hidden `<pre class="fe-item">`, and parses that.

Selecting the tiles by their alt text was the bug that made a census of a hundred pages read zero
eyes: the eye's tile is not labelled the way the cluster jewels are, so it was never hovered while
the page was still marked read. The walk now records what it did, not what it hoped: `data-tiles`
on the harvest host is how many tiles it found, `data-tiles="0"` or no host at all means the page
was never looked at, and the parsers decide what each tooltip is instead of the selector deciding
before it. `CharacterPageScraper.EyeWalkVersion` versions that record, so a character read by an
older walk is opened again.

```text
Watcher's Eye
Prismatic Jewel
--------
Item Level: 85
--------
+42% to Critical Strike Multiplier while affected by Hatred
10% additional Physical Damage Reduction while affected by Determination
--------
Corrupted
```

| rule | meaning in the app |
|---|---|
| exactly one tooltip is read at a time, and the whole of it | the newest card; joining boxes glued two items into one block, and reading a single box of one card gave back its header and nothing else |
| a line naming `while affected by` (or a percentage) | a modifier |
| a modifier that names no aura | not this jewel's - dropped, because every modifier it rolls is conditional |
| fewer than two **rolled** modifiers in a block (`RankedCount`, not line count) | not a jewel - it always rolls two or three, so the page is left unread and opened again. Three implicits and no rolls is a failed read, not an empty jewel |
| a modifier not yet closed by an aura name | continues into the next line - but only when that line finishes the sentence and the pair closes on an aura (tooltip wrap) |
| digits replaced by `#` | `Pattern`, the ranking key |
| trailing `while affected by X` | `Aura` = `X` |
| the whole line `x% increased maximum Energy Shield` / `Life` / `Mana` (x is 4-6, no aura) | one of the three implicits: `IsResource` - counted, not ranked. The only lines flagged, and only as a complete sentence |
| no `Watcher's Eye` line in the block | not this jewel (a rare Prismatic Jewel) |
| `data-tiles` on `#forever-exiled-items` | how many item tiles the walk hovered; `0` = never read |

Combination identity = the sorted `Pattern` set. Shares are of the builds wearing a Watcher's Eye,
never of every build opened.

---

## Rate-limit etiquette implemented in the app

| behaviour | value |
|---|---|
| Minimum gap between requests | 5 s default (3 / 5 / 8 / 12 s in settings) |
| Requests in flight | 1 (serialised by `RequestPacer`) |
| On `429` | wait the full `Retry-After`, retry up to 4 attempts |
| After a `429` | steady interval × 1.5 (capped at 2 min) |
| On success | steady interval × 0.95 (floor 1 s) |
| Persistence | snapshot saved every few characters; sample is resumable |

## What a script returns

`EvaluateJavaScriptAsync` answers with a JSON string literal, and the Windows handler on a real machine
quotes it a second time. Text read through it therefore arrived with every escape intact: a jewel's
card came back as `Watcher's Eye\nPrismatic Jewel\n--------\n...` - one line, with the line breaks
printed as characters. `WatcherEyeParser` splits a block into lines and keeps the ones that name an
aura, so one line meant no modifier, and every eye was dropped as unreadable. Eighty pages of a census
were thrown away by an encoding the parser took for content.

Scripts that return text now return `b64:` + base64 of the UTF-8 bytes (`JsText.Encode`), and
`Core/Net/JsText.FromResult` decodes it: base64 cannot be escaped by an intermediate layer, and the
encoding is lossless for the Korean character names half the ladder uses. A result without the prefix
is unwrapped from one or two JSON literals and has its escapes decoded, so a call that still returns a
plain string behaves as before.

## How a tile names its card

An item tile in the rendered page is:

```html
<div class="cursor-pointer">
  <div data-tooltip-trigger="true" data-tooltip-id="r_1i" aria-describedby="r_1i_tooltip">
    <img alt="Watcher's Eye Prismatic Jewel" src="…/ElderJewel.png">
  </div>
</div>
```

and the card, while the pointer is on that tile, is the element with `id="r_1i_tooltip"` - the whole item
in it: name, base, `Limited to: 1`, `Item Level: 86`, the modifier lines, the flavour text.

That id is what the reader reads by. `HoverTile` returns the tile's alt *and* the id it names;
`TooltipText` asks for `#<id>_tooltip` first and only falls back to "the newest box on screen" when a
page names nothing. It also means a card can no longer be the previous tile's: the read asks for a
specific one.

## The items are in the payload, which is where the eyes were all along

A character page embeds its character as JSON: `character.clusterJewels[]` (which the cluster screen has
always read) and `character.items[]`, every equipped item with `name`, `typeLine`, `ilvl`, `corrupted`
and **`explicitMods`** - the modifier lines, as strings, exactly as a hover card prints them.

```json
{"name": "Watcher's Eye", "typeLine": "Prismatic Jewel", "ilvl": 85,
 "explicitMods": ["+42% to Critical Strike Multiplier while affected by Hatred",
                  "10% additional Physical Damage Reduction while affected by Determination"]}
```

`CharacterJsonParser.AddWatcherEye` renders that into the same `--------`-separated block a tooltip
produces and hands it to `WatcherEyeParser`, so both sources end in one parser and neither can drift.
`Parse` sets `CharacterSnapshot.ItemsFromPayload`, and the browser reader checks for `explicitMods` in
the document before it hovers anything: a page that carries them is written with no hover at all.

## The import code is not read

A character page prints an **Import Code for Path of Building**, and the page carries the text in a
hidden field. It is not decoded: an item's modifiers are read from the payload (`items[]`) or, when a
page has no payload, from the item's own hover card, and both of those are already the item as the
game prints it. The code was decoded for a while and the box that pasted it is gone; nothing in the
census depended on it.

## The browser the app reads with

The reader drives the frame's hidden WebView2, and a WebView2 creates its `CoreWebView2`
asynchronously - on the first navigation, or when something asks it to. A script evaluated in that
gap throws `ExecuteScriptAsync(): Failed because a valid CoreWebView2 is not present`, which is not a
page that failed to load; it is a browser that had not been made yet. So every read begins with
`EnsureCoreAsync`: it waits up to ten seconds for the platform control, calls
`EnsureCoreWebView2Async()` itself if nobody has, and a read that still has no core says so in the log
and returns an empty page instead of throwing.

Two consequences worth knowing when reading the log:

| line | meaning |
|---|---|
| `read …: the hidden browser has no CoreWebView2 after 10s` | nothing was read; the window never got a browser |
| `read …: the browser refused - …` | a script ran and the view went away under it; one page, not the run |
| `watcher's eyes: the first 3 pages could not be read - stopping` | a census that would have been four hundred empty reads |

## When poe.ninja changes something

1. The status bar shows `Sync failed: …` / `Sampling failed: …` with the HTTP status or the
   parser message.
2. The raw payload is written to `<AppData>/forever-exiled/diagnostics/*.bin`.
3. Decode it with `tools/verify_parsers.py` as a scratchpad — it already contains a protobuf
   reader and writer for exactly these messages.

## The bundled snapshot is synthetic

`tools/generate_demo_snapshot.py` writes `src/ForeverExiled.Core/Resources/demo-snapshot.json`
**without touching the network**. Skill popularity, average/peak DPS, class splits, accounts
and character names are all generated; only the cluster-jewel notables and the arithmetic are
real. The file identifies itself:

| field | value |
|---|---|
| `source` | `"sample"` (the app swaps the header badge to `SYNTHETIC SAMPLE` on this) |
| `synthetic` | `true` |
| `leagueName` | `"Allflame (demo)"` |
| `snapshotVersion` | `"demo-2026-11-07"` (real versions look like `1756-20261107-54805`) |

Never quote its numbers as league statistics — the real ladder is only reachable through
`Sync`, and the current live Allflame snapshot version comes from `index-state`.
