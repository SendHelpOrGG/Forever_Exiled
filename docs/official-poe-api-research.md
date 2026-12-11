# Replacing poe.ninja with Grinding Gear Games' official APIs

**Status:** research only — no code changed. Written 2026-11-07 against the live docs and live endpoints.
**Question:** what would it take to source Forever Exiled's data from the official Path of Exile 1
platform instead of poe.ninja, and what data does that platform actually provide?

---

## 0. The verdict, before the detail

Three sentences, because everything below is a consequence of them.

1. **The official API can give us the ladder and our own account's characters. It cannot give us
   anyone else's equipped items.** `GET /character` is documented as *"A list of all the account's
   characters"* and *"`name` is the name of one of the account's characters"* — it is account-scoped
   by construction, and there is no endpoint anywhere in the reference that returns another
   player's build.
2. **The ladder endpoint carries no skills.** A ladder entry is `rank`, `dead`, `public`,
   `character{ id, name, level, class, experience, depth, score }` and `account{ name, challenges,
   twitch }`. Not the gems, not the items, not the DPS. So even "which builds run Righteous Fire" —
   the question the whole app is built on — is not answerable from the official API alone.
3. **The one thing that would unblock us — a data licence or the public-stash stream — is behind a
   closed door:** the docs currently say *"We are currently unable to process new applications"*,
   and `service:*` scopes (ladder, public stashes) are reserved for confidential clients, i.e. a
   server we own.

None of that means the app is dead. It means the **source of truth has to change shape**, and there
are exactly four ways forward (§6). The rest of this document is the evidence for those four.

---

## 1. What the official platform is

| Host | What it serves | Auth |
| --- | --- | --- |
| `https://api.pathofexile.com` | The documented OAuth 2.1 API (profile, characters, stashes, leagues, ladders, public stashes) | Bearer token, scope per endpoint |
| `https://www.pathofexile.com/api` | The public site API — trade search/fetch, `trade/data/*`, leagues | none for `data/*`; trade is rate-limited per IP |
| `https://web.poecdn.com/api` | Currency Exchange history (hourly digests) | none |

### 1.1 Authorisation

OAuth 2.1, two client types (`/developer/docs/authorization`):

| | Confidential client (a server we run) | Public client (a desktop app) |
| --- | --- | --- |
| Grants | any (incl. `client_credentials`) | **Authorization Code + PKCE only** |
| Redirect URI (must be exact) | HTTPS on a domain we own | `http://127.0.0.1:<port>/callback` |
| Access token | 28 days | 10 hours |
| Refresh token | 90 days | 7 days |
| `service:*` scopes | yes | **no** |
| Rate limits | per client | shared with every other public client |

Scopes that matter to us:

| Scope | Gives | Client |
| --- | --- | --- |
| `account:profile` | `GET /profile` — uuid, name, twitch | public or confidential |
| `account:characters` | `GET /character`, `GET /character/<name>` — **the whole build**: `equipment`, `jewels`, `inventory`, `rucksack`, `guardian`, `passives{hashes, mastery_effects, jewel_data}` | public or confidential |
| `account:stashes` | `GET /stash/<league>[/<id>]` | public or confidential |
| `account:leagues` | `GET /account/leagues` (incl. private leagues) | public or confidential |
| `account:league_accounts` | `GET /league-account/...` atlas passives | confidential, `client_credentials` |
| `service:leagues` | `GET /league` | confidential only |
| `service:leagues:ladder` | `GET /league/<league>/ladder` | confidential only |
| `service:psapi` | `GET /public-stash-tabs` — the firehose of every public stash | confidential only, on special request |
| `service:cxapi` | currency exchange (also public) | confidential only |

### 1.2 Registration

> "#### We are currently unable to process new applications."
> — `/developer/docs/index`, *Registering your Application*

Existing applications can still be managed at `/my-account/applications`. **We do not have one, and
cannot get one today.** That single sentence is the biggest constraint in this document: it rules out
`service:*` scopes, so it rules out the documented ladder endpoint and the public-stash stream, and it
rules out ever asking a user to authorise us until it lifts.

### 1.3 Policies we would be signing up to (`/developer/docs/index`)

- **User-Agent, mandatory and formatted:**
  `User-Agent: OAuth {$clientId}/{$version} (contact: {$contact}) …`
  e.g. `OAuth forever-exiled/1.0.0 (contact: someone@example.com)`.
- **Rate limits are dynamic and header-driven.** `X-Rate-Limit-Policy`, `X-Rate-Limit-Rules`,
  `X-Rate-Limit-{rule}` = `hits:period:penalty`, `X-Rate-Limit-{rule}-State` = `hits:period:active`,
  and `Retry-After` on a 429. *"Exceeding these limits frequently will result in your application
  access being revoked."*
- **Invalid requests count.** Every 4xx (including 401/403/**429**) counts toward a threshold that can
  get the caller restricted. So "hammer it and back off" is exactly the wrong strategy.
- **No reverse-engineering:** *"It is against our Terms of Use (section 7i) to reverse-engineer
  endpoints outside of this documentation."*
- **No imitation of GGG**, and every public app should carry: *"This product isn't affiliated with or
  endorsed by Grinding Gear Games in any way."*
- **Desktop apps are permitted but not encouraged; they must use a public OAuth client.** Web apps are
  the shape they prefer (credentials on a server, caching on a server, fewer calls per user).
- **No commercial revenue from their IP.**

---

## 2. What the data actually is, endpoint by endpoint

### 2.1 Public today, no token (verified live while writing this)

**`GET https://api.pathofexile.com/leagues?type=main`** — the league catalogue. Verified: returns
`Standard`, `Hardcore`, `Solo Self-Found`, … and the current challenge league **`Covens`**
(`id: "Covens"`, `category: { id: "Coven", current: true }`, started 2026-11-13) plus
`Hardcore Covens`, `SSF Covens`, `HC SSF Covens`, `Ruthless Covens`, and the rest.

**`GET https://api.pathofexile.com/ladders/{league}?limit=&offset=&type=&accountName=`** — verified
live with `limit=2` on `Standard`:

```json
{"total":15000,"entries":[
  {"rank":1,"dead":false,
   "character":{"id":"cc248e0d…","name":"PenDora","level":100,"class":"Scion","experience":4250334444},
   "account":{"name":"Jin_melike#2945","challenges":{"set":"AuguryRuthless","completed":0,"max":8}}},
  {"rank":2,"dead":false,"public":true,
   "character":{"id":"b23f4882…","name":"TaylorSwiftVEVO","level":100,"class":"Scion","experience":4250334444},
   "account":{"name":"PeakingDuck#4718","challenges":{…},"twitch":{"name":"peakingduck"}}}]}
```

- **Top 15,000 entries per league**, hard cap; asking past it returns an empty array.
- `limit` default 20, **max 200** (per the archived reference page), `offset` to page.
- `type=` `league` (default) | `pvp` | `labyrinth`; `accountName=` filters within the first 15,000.
- Account names carry their discriminator (`PeakingDuck#4718`) — URL-encode `#` as `%23`.
- This endpoint is **not in the current reference**; it is documented in GGG's archived reference
  (`s3.pathofexile.com/developer/docs/api-resource-ladders`). It works, unauthenticated, today.
  Treat it as public-but-legacy: usable, not promised.

**`GET https://www.pathofexile.com/api/trade/data/items`**, **`…/data/stats`**, **`…/data/static`** —
static game data. Verified: `/data/static` returns the currency list (`{"result":[{"id":"Currency",
"entries":[{"id":"alt","text":"Orb of Alteration",…}]}]}`). **These carry no rate-limit headers at
all** — they are meant to be downloaded and kept.

**`POST https://www.pathofexile.com/api/trade/search/{league}`** → `{id, result:[itemIds], total}`;
**`GET https://www.pathofexile.com/api/trade/fetch/{ids}?query={id}`** → the listings, each a full
`Item`. This is the **only** public source of real rolled modifiers: `explicitMods`, `implicitMods`,
`enchantMods`, `ilvl`, `corrupted`, `properties`, `note` (price), `listing.account.name`.

Measured limits (community-measured, and the docs say to read the headers, not to hard-code):

| Policy | Triplets `hits:period:penalty` |
| --- | --- |
| `trade-search-request-limit` (signed out, per IP) | `5:10:60`, `15:60:300`, `30:300:1800`, `600:21600:3600` |
| `trade-fetch-request-limit` | `12:4:10`, `16:12:300`, `50:300:300`, `1000:21600:1800` |
| `/api/trade/data/*` | none |

Practical consequences: **10 item ids per fetch call**, ~100 ids per search page, and a sustained
ceiling around **one search every 10 seconds**. A 429 is charged against the invalid-request
threshold, and a bad enough streak locks the IP out for tens of minutes.

**`GET https://web.poecdn.com/api/currency-exchange[/<realm>][/<id>]`** — hourly currency-exchange
digests, public, no auth, history only (never the current hour).

### 2.2 OAuth, account-scoped — the whole build, for one account

The reference is explicit, in the section titled **Account Characters**, scope `account:characters`:

> `GET /character[/<realm>]/<name>`
> - `name` is the name of **one of the account's characters** (required)
> - Returns: The character requested including their equipment, inventory, and passive skill information.

The only parameters are `realm` and `name`. There is **no `accountName=`** anywhere in the endpoint —
which is why "`account:characters`" is described in the authorisation docs as the grant *"used when your
application needs access to act on another user's behalf"*: the token belongs to **that user**, handed
over by that user's own login. It is a consent mechanism, not a lookup.

`GET /character/<name>` returns (`/developer/docs/reference`, `type-Character`):

```
id, name, realm, class, league, level, experience, ruthless, expired, deleted, current,
equipment[]      // Item — every equipped item, each with explicitMods / implicitMods / enchantMods
jewels[]         // Item — the jewels socketed in the passive tree, Watcher's Eye included
inventory[], rucksack[], guardian[], wickerman[]
passives { hashes[], hashes_ex[], mastery_effects{}, jewel_data{} }   // cluster jewels live here
```

`Item` carries `name`, `typeLine`, `baseType`, `rarity`, `ilvl`, `corrupted`, `explicitMods[]`,
`implicitMods[]`, `enchantMods[]`, `utilityMods[]`, `properties[]`, `sockets[]`, `socketedItems[]`,
`flavourText[]`. **This is the entire data model Forever Exiled reverse-engineered out of tooltips,
as clean JSON — for our own account.**

`passives.jewel_data` is the cluster-jewel payload: `subgraph.groups` / `subgraph.nodes` with each
`PassiveNode`'s `name`, `isNotable`, `masteryEffects`, `expansionJewel{size,index,proxy,parent}`.
That is the cluster tab's data too, properly.

### 2.3 OAuth, service-scoped — the documented ladder and the firehose

- `GET /league/<league>/ladder?sort=xp|depth|depthsolo|ancestor|time|score&limit=&offset=`
  (`service:leagues:ladder`) — same shape as the legacy ladder, `limit` max **500**, 15,000 cap.
- `GET /league/<league>/event-ladder` — private-league event ladders.
- `GET /public-stash-tabs` (`service:psapi`) — every public stash in every league, streamed with a
  `next_change_id`, 5-minute delay. **This is the stream poe.ninja-class sites live on**, granted on
  special request, and it still only shows stashes, not equipped gear.

Both require a confidential client. Both are closed to us today.

### 2.4 Data exports

Only the passive tree and atlas tree, on GGG's own GitHub:
`grindinggear/skilltree-export`, `grindinggear/atlastree-export`. Everything else — gems, base
items, modifier text — is *not* officially exported; the closest thing is `trade/data/*`.

---

## 3. What is not available, stated plainly

- **Another player's equipped items.** No endpoint. Not in `reference`, not in `data`, not in the
  OAuth API. The docs list resources exhaustively and then say: *"Requests for access to any other
  internal website APIs or in-game resources will be denied."*

  **This is the one people doubt, so here is the proof beyond the wording** — the ecosystem's own
  behaviour. `poeladder.com` ranks players by the uniques on their characters, including *"any jewels
  placed in their characters' skill trees"*: exactly our feature. Its FAQ says it consumes *"GGG's
  Account Stashes and Account Characters API endpoints"* and that *"without a valid token, PoE Ladder
  would be unable to monitor your stashes and characters"* — so it makes **every user log in** and
  keeps the resulting token for ~90 days. A site whose entire product is "index the jewels on
  characters" cannot read characters it lacks a token for. That is what "account-scoped" means in
  practice.

- **Where the intuition is right, and what it actually is.** There *are* endpoints that return another
  player's items — the website's own internal ones, roughly
  `www.pathofexile.com/character-window/get-characters?accountName=` and
  `.../character-window/get-items?accountName=&character=`. These are what poe.ninja-class sites
  actually use to build a build index, and no OAuth scope unlocks them because **they take no token at
  all** — they read whatever the target account has made public. They are undocumented, they are the
  literal subject of ToS section 7i, and "requests for access to other internal website APIs will be
  denied" is GGG describing them. (The public profile page verified in §7's source list is the same
  data behind a nicer face.) Using them is option **C** — a choice to make deliberately, not a
  capability we were missing.

- **A character's skills/gems as data.** Only as items (`equipment[].socketedItems[]`), and only for
  an account that authorised us.
- **Ladder filtered by skill.** No such parameter, at any tier.
- **DPS.** Nowhere. It is poe.ninja's own derived metric.

---

## 4. Why this app got banned, in the source's own words

poe.ninja now publishes an API page (`https://poe.ninja/docs/api`) that is unambiguous:

> "The builds / profiles API, and every other non-economy endpoint (character, Path of Building,
> authentication), are internal. They are undocumented, unsupported, **and not available for
> third-party use**… Clients that misbehave against these endpoints, or make excessive use of the
> economy endpoints, **will be blocked**. … Grinding Gear Games offers an official API you can apply
> for."

And the reason they give for closing it is exactly our use case:

> "It is significantly more performance-intensive to serve than economy data… Many players
> deliberately hide their characters or make their profiles private, and they change these settings
> frequently… Serving that data to third parties directly would bypass that privacy choice."

So: the door we were using is closed by policy, not by accident, and reopening it is not a technical
problem. What remains *allowed* on poe.ninja is its **economy** endpoints only
(`/poe1/api/economy/leagues`, `/exchange/current/overview`, `/stash/current/item/overview` —
which includes `type=UniqueJewel`, i.e. Watcher's Eye pricing).

`docs/poe-ninja-api.md` in this repo documents the internal endpoints the app calls (protobuf search +
`/poe1/api/builds/...`). **All of it is now off-limits and has to go.**

### 4.1 So how *does* poe.ninja get its build data? (the question worth answering)

It uses GGG's data — but not through the door we are allowed to knock on, and the difference is
visible in their own announcements.

**They crawl.** The internal endpoints every tool in this space reaches for are the website's
character window:

```
https://www.pathofexile.com/character-window/get-characters?accountName={account}&realm=pc
https://www.pathofexile.com/character-window/get-items?accountName={account}&realm=pc&character={name}
```

Those are exactly what a builds index needs: an account's character list, and one character's
`items[]` / `jewel_data`. They take **no OAuth token** — they serve whatever the target account has
made public — which is why a builds index is possible at all without asking every player's
permission. They are also undocumented, and GGG's docs describing them as *"other internal website
APIs"* whose access *"will be denied"* is ToS section 7i aimed at this practice. Reddit's
r/pathofexiledev reference threads from 2021 through 2025 name these two URLs as *the* way to
reproduce poe.ninja, alongside the observation that poe.ninja "sometimes keeps the character's items
after they are deleted" — i.e. they snapshot a crawl, not a live query.

**They have, or had, legacy standing.** The community's summary is that poe.ninja *"has access to a
legacy API to get ladder builds for PoE1"*, distinct from the documented OAuth API. Whatever its
exact shape, it is not something a new applicant can register for.

**And they ask for consent where the crawl cannot reach.** This is poe.ninja's own post about
poe2.ninja's Builds launch (April 2025):

> "Grinding Gear Games have made their OAuth character APIs available, which means that you can now
> **connect your account** to get your character included in the Builds section if it is high enough
> level **even if you are not on the game's ladder**."

Read that as a confession of the architecture: on PoE 2, where there is no legacy character-window
endpoint to crawl, the *only* way poe.ninja gets a character's gear is that the player connects their
account. If `account:characters` allowed reading arbitrary players' characters, this announcement
would not exist. It is the clearest proof available that OAuth here means consent, not lookup.

**The myth to bury.** Several popular "how poe.ninja works" write-ups state that the official ladder
API returns *"class, ascendancy, tree, gems and equipped items"*. It does not — §2.1's `LadderEntry`
table and GGG's own type list contain `rank`, `dead`, `public`, `character{id,name,level,class,
experience,depth,score,time}` and `account{name,realm,guild,challenges,twitch}`. The tree and the gear
come from somewhere else. That sentence, repeated across SEO pages, is most likely where the belief
that "the official API gives you anyone's build" comes from.

**Net:** poe.ninja is not a counter-example to §2 and §3. It is a demonstration of option **C** —
crawl the primary source, at scale, with snapshotting — plus an old arrangement we cannot obtain.

---

## 5. Gap analysis: the app's five questions against the official platform

| # | Question the app answers | Official API | Official website (HTML) | Trade API | poe.ninja economy |
| --- | --- | --- | --- | --- | --- |
| 1 | Which builds run gem X | ✗ (ladder has no skills) | ~ derived from socketed gems on a character page | ✗ | ✗ |
| 2 | Which of them wear a Watcher's Eye | ✗ | ✓ character page: equipped + tree jewels with modifier text | ✗ | ✗ |
| 3 | Which eye mods, how popular | ✗ | ✓ (same page) | ✓ **for listings**, not builds | ✗ |
| 4 | Which builds run a given jewel | ✗ | ✓ (same page) | ✗ | ✗ |
| 5 | Prices / market | ✓ currency exchange | — | ✓ listings | ✓ (economy only) |
| — | Our own account's builds | ✓ **exactly**, as JSON, via `account:characters` | ✓ | — | — |
| — | Ladder: who is at the top, per league | ✓ 15,000 per league, public and legacy | ✓ | — | ✗ |

Read column 2 carefully: **every question the eye tab asks is answerable from a character page — just
not from the API.** "Official API" and "official data" are not the same thing.

---

## 6. The four ways forward

### A. Official-only, market-shaped (no scraping of anything)

Ladder from `api.pathofexile.com/ladders` + prices and modifier supply from the trade API and the
currency-exchange endpoint.

- **Answers:** who is at the top of each league and in what class mix; what Watcher's Eyes are on the
  market, with which modifier combinations, at what price; what a build costs.
- **Cannot answer:** "which builds wear one". The denominator becomes *listings*, not *builds*.
- **Cost:** low. HTTP only — no WebView, no Cloudflare, no rate-limit cliff (data downloads are free,
  ladders are one call per 200 characters, the market is a paced trickle).
- **Risk:** **zero** against every policy quoted above.
- **Product cost:** the eye tab stops being "what meta builds run" and becomes "what the league's
  jewel supply looks like". That is a different, and honestly still interesting, product.

### B. Opt-in accounts (the only *pure-API* way to real builds)

The user authorises us with a public OAuth client (`account:characters`), and we read **their**
characters — real items, real jewels, real cluster subgraphs, as JSON.

- **Answers:** everything, for the accounts that opt in.
- **Precedent:** this is precisely how `poeladder.com` works today (see §3) — every user signs in,
  the token is kept ~90 days, and the site indexes their characters' gear and tree jewels.
- **Blocker:** we have no client id and cannot get one today (*"unable to process new applications"*).
- **Shape if it opens:** desktop app + PKCE + `http://127.0.0.1:<port>/callback`, one crawl per
  user-session, aggregate locally, share only what each user chooses to contribute. Token handling is
  a real security surface (10-hour access tokens, 7-day refresh), and the shared public-client rate
  budget is a design constraint.

### C. Ladder from the official API, characters from the official website (HTML)

Verified while writing this: `https://www.pathofexile.com/account/view-profile/PeakingDuck-4718/characters`
renders, **without a login**, the account's character list (name, level, class, league) and a selected
character's equipment and passive-tree jewels, including their modifier text. That is the same page
poe.ninja itself reads to build its index — the primary source rather than a third party.

- **Answers:** all five questions, with real data, for public profiles.
- **Cost:** one page load or one `character-window` call per character (~200–300 KB), a cache, a
  crawl budget. 360 characters ≈ 100 MB ≈ 6 minutes at one request per second — the same order as
  today's run. This is, near enough, what poe.ninja itself does for PoE 1 (§4.1).
- **Risk:** this is still scraping. Not of poe.ninja's private API, but of GGG's site: the docs
  discourage undocumented *endpoints* (§7i) and say nothing explicit about public HTML pages; the
  community has done it for a decade, and GGG's own answer to it was the public-stash API. It is
  tolerated-but-unsupported, and it must be polite — one identifiable User-Agent, ≤1 rps, conditional
  requests, no parallel bursts, stop on 429.
- **Honest note:** if "we were asked to stop" happens again, it happens here. That is the trade for
  keeping the product's actual question.

### D. Ask GGG

The only route that makes B or C unnecessary, and the one poe.ninja's docs point at.
Two asks, in order of realism:

1. **A registered application** (`client_credentials`, `service:leagues:ladder` + `service:leagues`),
   so the ladder is documented instead of legacy, and — if it opens — `account:characters` for an
   opt-in flow.
2. **`service:psapi`** or a data licence, which is what the sites that index builds actually hold.

Everything here is written down so the application can be specific about scopes, volume and purpose
instead of vague. Registration being closed today does not mean it stays closed; a well-scoped
application with a named contact and a real caching plan is the thing to send when it reopens.

---

## 7. What I recommend

**Phase 0 — stop the bleeding (no user-visible change).**
Remove `docs/poe-ninja-api.md`'s endpoints from the code path, delete the protobuf client, and make
the app fully offline on its saved snapshot. Nothing calls poe.ninja again. Any user still pointed at
the old build stops generating traffic today.

**Phase 1 — official data in, official data only (ship this next).**
Replace the ladder with `api.pathofexile.com/leagues` + `/ladders/{league}` (both public, both
verified), keep the league picker, and keep every screen that can be fed from it. Add the door that
is wide open and genuinely new: **the Watcher's Eye market** — trade search narrowed to
`type: "Watcher's Eye"`, `explicitMods` off 10-item fetches, giving modifier pairs, prices and
supply. Same cards, same thresholds, honest new denominator ("of the N jewels listed").

**Phase 2 — decide the build question.**
One of: C (keep the product, crawl the primary source politely, accept the risk), B (wait for
registration, then opt-in accounts), or A-only (the product becomes "the ladder and the market").
This is a product decision, not an engineering one, and it should be made explicitly rather than
drifted into.

**Phase 3 — apply to GGG.**
Even if Phase 2 goes with C, an application in flight is what turns tolerated into supported.

### What phase 1 costs, concretely

| Call | Count | Notes |
| --- | --- | --- |
| `/leagues?type=main` | 1 | cache for the session |
| `/ladders/Covens?limit=200` | ceil(N / 200) — 75 for the full 15,000 | 200 entries/call, ~20 KB each |
| `trade/data/items`, `trade/data/stats` | 2 | no rate-limit headers; download and keep |
| trade search (Watcher's Eye) | 1 per query, ≤ 1 per 10 s sustained | 30 per 300 s ceiling |
| trade fetch | 1 per 10 jewels, ≤ 16 per 12 s | the 10-id limit is per call |
| currency exchange | 1 per hour | hourly digests |

The eye tab's old shape — 18 gems × 20 builds = 360 page loads in ~16 s of browser time — becomes,
under Phase 1, ~120 trade calls across ten minutes (or ~6 minutes of one-per-second page loads under
C). Slower, and paced by *their* headers rather than ours. That is the price of not being blocked, and
it fits a desktop app that already runs its crawl in the background.

---

## 8. What changes in the codebase, when we start

| Now | After |
| --- | --- |
| `Services/BrowserPageReader.cs` (WebView2, JS, tooltips, `minRows`, rails) | `Net/OfficialApiClient.cs` (`HttpClient`, UA, header-driven pacing) + `Net/HtmlPageReader.cs` only if C is chosen |
| `Net/BuildsPageScraper.cs`, `NotablesPageScraper.cs` | `LadderClient` over `/ladders/{league}` — most of the parser is deleted, not ported |
| `Net/CharacterPageScraper.cs` (tooltip walk, `EyeWalkVersion`, `MinimumMods`) | `Item` deserialiser: `explicitMods` → `WatcherMod{Text, Pattern, Aura, IsResource}` — `WatcherEyeParser`'s regexes survive almost intact, they just eat clean text instead of tooltip HTML |
| `Analysis/SyncService.SampleWatchersEyesAsync` (per-gem census, 20 a gem) | one pass over a pool: read N characters, classify by their gems, counts fall out per gem (no per-gem page exists to ask) |
| `AppSettings{ SampleDepth, MinPopularityPercent }` | keep the depth (`SampleDepth` = how many characters to read), drop the popularity floor's page semantics |
| `SnapshotDocument{ Skills[], Characters[] }` | unchanged in shape; `Skills` gains a "sampled" count instead of a league count |
| `docs/poe-ninja-api.md` | archived as history; the file stops describing anything the app does |

The parts that survive untouched are the interesting ones: `MetaAnalyzer`, `WatcherEye`'s
implicit/roll rule, the whole UI, and the app's honesty rules. **The data layer is a replaceable
organ, and this is the moment to replace it.**

---

## 9. Open questions for you (they decide the plan, not the code)

1. **The build question, in one line:** is Forever Exiled *"what the ladder's builds actually run"*
   (needs C or B or D), or *"what the league's jewels are and cost"* (Phase 1 alone)?
2. **A backend:** are you willing to run a small server? It is required for the documented ladder
   (`service:*`), for one shared User-Agent, and for caching. It is not required for Phase 1.
3. **Do we apply to GGG now**, even while closed, so the application is in the queue — and who is the
   named contact in the User-Agent string?

---

## Appendix — sources

| What | Where |
| --- | --- |
| Intro, policies, UA format, errors, rate-limit headers, registration closed | `https://www.pathofexile.com/developer/docs/index` |
| Endpoint reference, scopes per endpoint, `Item`/`Character`/`LadderEntry` types | `https://www.pathofexile.com/developer/docs/reference` |
| OAuth 2.1, client types, scopes, grants | `https://www.pathofexile.com/developer/docs/authorization` |
| Data exports (passive tree, atlas tree only) | `https://www.pathofexile.com/developer/docs/data` |
| Legacy public ladder reference | `http://s3.pathofexile.com/developer/docs/api-resource-ladders` |
| poe.ninja's own API policy (builds API closed; economy allowed) | `https://poe.ninja/docs/api` |
| How poe.ninja actually sources builds (crawl + legacy access + OAuth consent on PoE2) | §4.1 of this doc; `https://poe.ninja/posts/dawn-of-the-hunt` (their own words: "connect your account… even if you are not on the game's ladder"); r/pathofexiledev threads naming `character-window/get-items` |
| Proof that character reads are per-user consent, not lookup | `https://poeladder.com/faqs` — indexes characters' worn uniques and tree jewels, and requires every user to log in for a token |
| Live verifications while writing this | `GET api.pathofexile.com/leagues?type=main&limit=50` → `Covens` + 14 others · `GET api.pathofexile.com/ladders/Standard?limit=2` → `total: 15000` · `GET www.pathofexile.com/api/trade/data/static` → currency list · `GET www.pathofexile.com/account/view-profile/PeakingDuck-4718/characters` → character list + items, no login |
| Trade rate-limit measurements | GGG forum thread 3056323; r/pathofexiledev threads on `trade-search-request-limit`; header policies as reported by maintained clients |
