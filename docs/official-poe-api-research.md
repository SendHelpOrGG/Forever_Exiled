# Replacing poe.ninja with Grinding Gear Games' official APIs

**Status:** research only — no code changed. Written 2026-11-07 against the live docs and live endpoints.
**Question:** what would it take to source Forever Exiled's data from the official Path of Exile 1
platform instead of poe.ninja, and what data does that platform actually provide?

---

## 0. The verdict, before the detail

1. **The documented OAuth API gives us the ladder and *our own* account's characters — and nobody
   else's.** `GET /character/<name>` is *"the name of **one of the account's characters**"*, scoped to
   the token holder's account by construction. No scope changes that; a token is not the missing
   ingredient. (poe.ninja's own PoE 2 announcement is the proof: their builds only contain players who
   connected their account.)
2. **But another player's gear *is* readable on Path of Exile 1** — through GGG's older website
   endpoints, `character-window/get-items` and `get-passive-skills`, which need **no token**, serve any
   public profile, and are exactly what Path of Building's "Import By Account Name" and poe.ninja's
   PoE 1 index use (§2.3). Undocumented, grey, alive as of November 2026 — but available.
3. **The ladder carries no skills.** A ladder entry is `rank`, `dead`, `public`,
   `character{ id, name, level, class, experience, depth, score, time }` and `account{ name, realm,
   guild, challenges, twitch }`. Not the gems, not the items, not the DPS — so "which builds run
   Righteous Fire" needs per-character reads on top of the ladder, whichever door we use.
4. **The properly sanctioned version of that door — `service:leagues:ladder`, `service:psapi` — is
   closed:** the docs say *"We are currently unable to process new applications"*, and `service:*`
   scopes require a confidential client, i.e. a server on a domain we own.

So the honest question is not "can we get the data" — **we can, for PoE 1, today, without a token** — it
is "do we accept that the way we get it is undocumented and reserved by ToS 7i, or do we change the
product so everything we fetch is sanctioned". Those are options **C** and **A** in §6, and the rest of
this document is the evidence for choosing between them.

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

### 2.3 The legacy character endpoints (PoE 1) — alive, and the reason everyone thinks it's an API

The website has its own JSON endpoints for other players' characters. They predate the OAuth API,
they take **no token**, and for a public profile they answer anyone:

```
GET https://www.pathofexile.com/character-window/get-characters?accountName={account}&realm=pc
GET https://www.pathofexile.com/character-window/get-items?accountName={account}&realm=pc&character={name}
GET https://www.pathofexile.com/character-window/get-passive-skills?accountName={account}&realm=pc&character={name}
```

- **`get-items`** → `items[]`, each with `name`, `typeLine`, `baseType`, `ilvl`, `corrupted`,
  `explicitMods`, `implicitMods`, `enchantMods`, sockets and socketed gems.
- **`get-passive-skills`** → `hashes` (allocated nodes), `hashes_ex`, `mastery_effects`, and
  **`jewel_data`** — the jewels socketed in the tree, including a Watcher's Eye and any cluster
  jewel with its full `subgraph`. This single call is the eye census's entire input.
- `POESESSID` (a session cookie) is needed only for a profile that has characters hidden.

**Status: still working, and verified by people other than me.** A `poe_mcp_suite` issue reproduces
`character-window/get-items` succeeding on `2026-06-04` while GGG had already shut down
`get-stash-items` (403, code 6) — *"Character endpoints (get-items) work fine with the same
POESESSID."* A `pobt` pull request merged `2026-11-24` imports PoE 1 characters *"by account name, with
a POESESSID for a private profile"*. Path of Building Community Fork's Import tab has, today, exactly
two routes: **"Import From Your Account"** (OAuth) and **"Import By Account Name"** (a public
profile). And `poeladder.com` chooses to use OAuth instead — its own choice, not a requirement.

**So: the distinction is not "API vs scraping", it is *whose account*.**

| You want | Mechanism | Token | Game |
| --- | --- | --- | --- |
| Your own characters | `api.pathofexile.com/character/<name>`, OAuth `account:characters` | yes, yours | PoE 1 **and** PoE 2 |
| Anyone's **public** characters | `character-window/*` on `www.pathofexile.com` | **none** | **PoE 1 only** |
| Anyone's **private** characters | nothing | — | — |
| Anyone's characters | `www.pathofexile.com/account/view-profile/<name>/characters` (HTML) | none | PoE 1 |

PoE 2 is the tell: there is no `character-window` for it, and poe.ninja's PoE 2 builds only contain
players who connected their account (§4.1). That asymmetry is the whole story.

**What makes it grey rather than green:** these endpoints are undocumented, and GGG's docs reserve
"other internal website APIs" for denial (ToS 7i). No OAuth scope makes them official — a token is
not the missing ingredient, which is the part most summaries get wrong. A scraped page and a
`character-window` call are the same act with different plumbing.

### 2.4 OAuth, service-scoped — the documented ladder and the firehose

- `GET /league/<league>/ladder?sort=xp|depth|depthsolo|ancestor|time|score&limit=&offset=`
  (`service:leagues:ladder`) — same shape as the legacy ladder, `limit` max **500**, 15,000 cap.
- `GET /league/<league>/event-ladder` — private-league event ladders.
- `GET /public-stash-tabs` (`service:psapi`) — every public stash in every league, streamed with a
  `next_change_id`, 5-minute delay. **This is the stream poe.ninja-class sites live on**, granted on
  special request, and it still only shows stashes, not equipped gear.

Both require a confidential client. Both are closed to us today.

### 2.5 Data exports

Only the passive tree and atlas tree, on GGG's own GitHub:
`grindinggear/skilltree-export`, `grindinggear/atlastree-export`. Everything else — gems, base
items, modifier text — is *not* officially exported; the closest thing is `trade/data/*`.

---

## 3. What is not available, stated plainly

- **Another player's equipped items *through the documented OAuth API*.** No endpoint, no scope. Not in
  `reference`, not in `data`: `GET /character/<name>` means *one of the account's characters*. The docs
  list resources exhaustively and then say: *"Requests for access to any other internal website APIs or
  in-game resources will be denied."*

  **The ecosystem proof, for anyone who doubts the wording:** `poeladder.com` ranks players by the
  uniques on their characters, including *"any jewels placed in their characters' skill trees"* —
  exactly our feature. Its FAQ says it consumes *"GGG's Account Stashes and Account Characters API
  endpoints"* and that *"without a valid token, PoE Ladder would be unable to monitor your stashes and
  characters"*, so it makes **every user log in** and keeps the token ~90 days. It uses OAuth *by
  choice*, for its "opt-in service" framing and 90-day durability — not because the alternative is
  unavailable.

- **Different question, different answer — and this is the part that is genuinely available.** Another
  player's gear **is** readable for PoE 1, through the legacy `character-window` endpoints (§2.3),
  which need no token at all, and through the public profile page. That is how Path of Building's
  "Import By Account Name" and poe.ninja's PoE 1 index work. It is undocumented, it is grey, and it is
  option **C** — but it is not blocked, and no amount of OAuth would change it either way.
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

The internal endpoints the app used to call (a protobuf builds search, the per-snapshot version hash,
`/poe1/api/builds/...`) were deleted from this repository along with the crawler that spoke them: the
app now reads one bundled document and has no network layer at all. What they looked like is not
recorded here on purpose — there is nothing left to wire them back into.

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

## 5. Gap analysis: the app's five questions against every source we could use

| # | Question the app answers | OAuth API | `character-window/*` (PoE 1, public) | Profile page HTML | Trade API | poe.ninja economy |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Which builds run gem X | ✗ (ladder has no skills) | ✓ socketed gems in `get-items` | ~ same, as text | ✗ | ✗ |
| 2 | Which of them wear a Watcher's Eye | own account only | ✓ `get-passive-skills` → `jewel_data` | ✓ | ✗ | ✗ |
| 3 | Which eye mods, how popular | own account only | ✓ `explicitMods` per jewel | ✓ | ✓ **for listings**, not builds | ✗ |
| 4 | Which builds run a given jewel | own account only | ✓ same call | ✓ | ✗ | ✗ |
| 5 | Prices / market | ✓ currency exchange | — | — | ✓ listings | ✓ (economy only) |
| — | Our own account's builds (incl. private) | ✓ **exactly**, `account:characters`, JSON | ✓ (needs POESESSID) | ✓ | — | — |
| — | Anyone's builds, PoE 1 | ✗ | ✓ | ✓ | — | — |
| — | Anyone's builds, PoE 2 | ✗ | **does not exist** | ✗ | — | ✗ |
| — | Ladder: who is at the top, per league | ✓ 15,000/league, public + legacy | — | ✓ | — | ✗ |

Two things to read off that table. **Every question the eye tab asks is answerable for PoE 1 without a
token** — just not through the documented API. And **the "no token" column is PoE 1 only**: on PoE 2 the
same questions need per-user OAuth consent, which is why poe.ninja's PoE 2 builds are opt-in.

"What's available" and "what's supported" are different columns here, and the app has to live in the
gap between them.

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

### C. Ladder from the official API, characters from GGG's legacy character endpoints (PoE 1)

Ladder from `api.pathofexile.com/leagues` + `/ladders/{league}`. Characters from
`character-window/get-items` and `character-window/get-passive-skills` (§2.3), which are GGG's own
endpoints, answer without any token for a public profile, and are exactly what Path of Building's
"Import By Account Name" and poe.ninja's PoE 1 index use. The public profile page is the fallback if
those ever stop answering.

- **Answers:** all five questions, with real structured data (`explicitMods`, `jewel_data`), for public
  profiles. This is the only option that keeps the app's actual product.
- **Calls per character: 2** (`get-items` + `get-passive-skills`); the account's character list is 1
  more per account, shared across its characters. 20 builds × 18 gems = 360 characters ≈ **720 calls
  ≈ 12 minutes** at one request per second, cacheable by character + league + day. Same order as the
  crawl the app already does, but JSON instead of HTML, so it is far cheaper per byte.
- **What it replaced in the codebase:** the tooltip parser, the character-page scraper and the hidden
  WebView2 that drove them are already deleted — the app has no network layer at all and reads one
  bundled document. What comes back is an `Item` deserialiser over `explicitMods[]` and
  `passives.jewel_data.subgraph`, which is structural where the old path was heuristic.
- **Risk:** undocumented and explicitly reserved by ToS 7i — *"Requests for access to any other internal
  website APIs … will be denied."* No OAuth token makes this official. It is the same act as scraping,
  with better plumbing, and it is what GGG's own docs call out. If we choose it, we choose it knowing
  the answer to "what happens if they say stop" is "the app goes back to option A".
- **Why it still looks reasonable:** it is the incumbent's architecture (§4.1), it is PoE 1 only, it
  respects the privacy settings that hide characters, and a polite client at ~1 rps for a few hundred
  characters is a rounding error next to a commercial index. That is an argument for it being
  *tolerated*, not for it being *sanctioned*.
- **Honest note:** if "we were asked to stop" happens again, it happens here.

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

| Deleted with the old pipeline | What the new one needs |
| --- | --- |
| `Core/Net/*` — poe.ninja client, protobuf reader, dictionary decoder, the two page scrapers, the search-response parser | `Net/OfficialApiClient.cs` over `HttpClient` (OAuth token, `User-Agent`, header-driven pacing) |
| `Analysis/SyncService.cs` — two-phase sync, resumable sampling, per-gem census | `LadderClient` over `/ladders/{league}` (200 a call, 15,000 cap) plus a character reader |
| `Analysis/WatcherEyeParser.cs` — tooltip text → modifiers | `Item.explicitMods[]` → the same modifier rules, over clean strings |
| `Analysis/ClusterJewelParser.cs` — item text → size, notables, grants | `passives.jewel_data.subgraph.groups/nodes` and `expansionJewel.size` |
| `App/Services/BrowserPageReader.cs` + the frame's hidden `WebView2` | nothing: a `HttpClient` and a cache |
| `Analysis/SnapshotStore.cs` — the league snapshot cache | `Analysis/AppStore.cs` (settings, log, diagnostics) plus a cache of documents |
| the **Sync** button, its busy veil, the league picker, the pacing/grading settings | an automated refresh; the bar carries the build stamp instead |

| Still here, unchanged | Why |
| --- | --- |
| `Analysis/MetaAnalyzer.cs`, `ClassShares`, `NotableNames`, `JewelText` | pure aggregation and text repair, fed by the document |
| `Models/*` | the document's shape is the contract; `Item` maps onto it |
| `Analysis/SampleData.cs`, `Resources/demo-snapshot.json` | the demo the UI is laid out against, and the seam the new source plugs into |
| every screen, the palettes, the share captions | data-shaped, not source-shaped |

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
| `character-window/*` alive in 2026; PoB's two import routes | `charleslucas/poe_mcp_suite` ISSUES.md (repro 2026-06-04: `get-items` works, `get-stash-items` 403) · `huacnlee/pobt` PR #26 merged 2026-11-24 ("by account name, with a POESESSID for a private profile") · PoB Community Fork Import tab: "Import From Your Account" / "Import By Account Name" |
| How poe.ninja actually sources builds (crawl + legacy access + OAuth consent on PoE2) | §4.1 of this doc; `https://poe.ninja/posts/dawn-of-the-hunt` (their own words: "connect your account… even if you are not on the game's ladder"); r/pathofexiledev threads naming `character-window/get-items` |
| Proof that character reads are per-user consent, not lookup | `https://poeladder.com/faqs` — indexes characters' worn uniques and tree jewels, and requires every user to log in for a token |
| Live verifications while writing this | `GET api.pathofexile.com/leagues?type=main&limit=50` → `Covens` + 14 others · `GET api.pathofexile.com/ladders/Standard?limit=2` → `total: 15000` · `GET www.pathofexile.com/api/trade/data/static` → currency list · `GET www.pathofexile.com/account/view-profile/PeakingDuck-4718/characters` → character list + items, no login |
| Trade rate-limit measurements | GGG forum thread 3056323; r/pathofexiledev threads on `trade-search-request-limit`; header policies as reported by maintained clients |
