# Forever Exiled

A desktop **.NET 10 MAUI (Windows / WinUI 3) MVVM app** that answers one Path of Exile 1
question properly: **which cluster jewel combinations do the best builds actually use?**

It reads poe.ninja's PoE 1 build ladder, keeps every **main skill above 1% popularity**,
grades those skills **by DPS**, and then pulls the equipped cluster jewels of their
top-DPS characters to rank the combinations per skill and across the whole league.

```
Winter Orb  →  Medium cluster  →  Eye to Eye + Repeater   53.8%   7 / 13 builds   73.8M avg DPS
```

> Those figures come from the **bundled demo snapshot**, which is synthetic — see
> [Demo data is not league data](#demo-data-is-not-league-data). Real numbers only exist
> after a Sync.

---

## What it does

**Meta (league-wide)**
- Builds in the ladder, skills tracked, builds sampled, distinct combinations found.
- Most popular Large/Medium combinations across *all* sampled builds, with the skills
  that use them and the build that anchors each one.
- Most-used notables, and a crafting card for the combination you select: target notables,
  minimum item level, the method routes with currency amounts, try counts and expected cost.

**Cluster Lab (the main screen)**
- Ranked main-skill rail: every skill above the popularity floor, sorted by peak DPS (or
  popularity), with a colour-coded damage-type accent and a DPS bar.
- Skill hero: average DPS, peak DPS, ladder popularity, build count, sampled-build count,
  dominant classes.
- Cluster-size switch (Large / Medium / Small) with live per-type counts.
- Crafting card: the selected combination priced with the cheapest ways to hit it, the
  minimum item level its notables need, and the odds for that level-gated pool.
- Combination cards: the notable set as chips, how many sampled builds run it, its share
  of the sample, the most common enchant type line, passive count, small-passive effect
  roll, weighted average DPS and the highest-DPS build using it.

**Settings**
- A page of its own in the study's shape: General and Themes as underline tabs, then three cards
  side by side — the ladder (league, snapshot, request pacing, source), sampling (builds per skill,
  popularity floor, grading, unique cluster jewels), and this device (palette, cache, data folder,
  CSV export). Every control writes through as you touch it; Save keeps the page, Cancel puts the
  settings back as they were when it opened.

Everything is **cached locally and resumable**: characters already fetched are never
fetched twice, so re-running an analysis gets faster and pressing Cancel never loses work.

---

## Requirements

| | |
|---|---|
| OS | Windows 10 1809 (17763) or later, x64 |
| SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download) |
| Workload | `dotnet workload install maui-windows` |

## Build & run

```powershell
dotnet workload install maui-windows          # once
dotnet build src/ForeverExiled.App -c Debug   # build the app
dotnet run   --project src/ForeverExiled.App  # unpackaged, no MSIX certificate needed
dotnet test  tests/ForeverExiled.Core.Tests   # parser + analyzer test suite
```

The app ships with a **bundled demo snapshot** so the entire UI is explorable before the
first network call. It is generated, not scraped: the header shows `SYNTHETIC SAMPLE`,
the league reads `Allflame (demo)`, and the snapshot version reads `demo — not the live
ladder`. Press **SYNC** to replace it with the real ladder for the selected league.

The header shows which build is running — `v1.0.0 · pipeline 9 · built 2026-11-08 17:32`. The
pipeline revision is bumped whenever sync behaviour changes, so "is this build new enough to have
the fix" is a question the screen answers.

**SYNC is the whole pipeline**: it grades the ladder, then reads the top builds of every
tracked skill so the cluster lab has characters to work with. One button, two phases, with the
phase named on the busy panel. The lab's **ANALYZE** / **SAMPLE ALL** buttons remain for
re-reading a single skill or everything on demand — already-sampled characters are skipped, so
they cost only what is new.

A skill the ladder could not grade (a failed request, or a pause from poe.ninja) is not left as
a silent dash: the rail labels it `not graded`, the status banner names how many skills are
affected and why, and the next sync retries them.

### Getting real data without the UI

The ladder is on poe.ninja, not inside this app. Anything that produces a snapshot JSON can
feed both the desktop app and the browser preview, so there is also a headless capture tool
that uses the same `SyncService` (plain .NET 10 console — no MAUI, no Windows):

```bash
dotnet run --project tools/ForeverExiled.Capture -- --preview
```

It walks the ladder, samples the top builds per skill, prints the leader combination and
writes `snapshot-allflame.json`; `--preview` also drops it in `preview/data/live-snapshot.json`
so the browser preview shows **real** numbers (the synthetic banner disappears once the
snapshot's `source` is `live`). It grades the same way the app does (one page per skill) unless
you pass `--quick`. Useful flags: `--skills 5 --depth 6 --pacing 3` for a quick
look, `--no-sample` for the ladder alone, `--help` for the rest.

### Demo data is not league data

`src/ForeverExiled.Core/Resources/demo-snapshot.json` is produced by
`tools/generate_demo_snapshot.py` and is **entirely synthetic**: skill shares, average and
peak DPS, class splits, account names, character names and the per-gem notable counts are
invented. Those counts are the sample projected onto the league — the share a notable has in
the sampled builds is the share it is given over all of the gem's builds — so the whole-gem
card has a ladder-sized bench to divide by without pretending the demo was scraped. Only the shape is
realistic — cluster notables come from the actual PoE pools, and every sum, average and
sampled-build count is internally consistent, so the aggregation can be verified against
it.

It exists because the alternative was an empty window with no network: the sample lets the
UI, the analysis and the CSV export be exercised offline and in CI. **Do not quote its
numbers as league statistics.** For reference, the live Allflame ladder currently has
Winter Orb near the top of the popularity chart; the demo has its own ordering and numbers.

Real data only arrives through **Sync**, which writes a normal cached snapshot (the demo is
only the fallback when no cache exists).

### Look at it without Windows

The MAUI build is Windows-only, so the repository also carries a **browser preview of the
same UI** — identical layout, palette and copy, driven by the bundled snapshot and the same
aggregation rules:

```bash
python3 preview/serve.py        # → http://localhost:8080
```

It is a design aid, not the app: the aggregation, search, sorting, size switch, meta
filters, ladder table and the popularity floor are live, while sync/analyze show a progress
overlay and explain that network access is disabled there. The preview opens on the same
synthetic demo snapshot and carries an unmissable banner saying so; drop a real crawl in as
`preview/data/live-snapshot.json` and the banner disappears. See
[`preview/README.md`](preview/README.md) for the real-vs-simulated breakdown.

A gem pick used to redraw the whole frame, and that was the hitch you felt between two gems: every
click parsed ~400 nodes again, re-inserted the backdrop plate, the bar and the gem rail, and — the
server sent `no-store` for everything — made the browser fetch and decode all thirty pictures over
again. A pick now rebuilds only the body's two columns and carries the gem rail over node for node
(the picked tile to the front, which is the order `picksHtml()` produces anyway), so the backdrop is
never repainted; it also no longer restarts `lit()`, whose grow-in is a 0.9 s *width* transition on
every bar in the frame, i.e. layout on each frame for a second after every click. The server
revalidates pictures and fonts instead (`no-cache`: a 304 on localhost, and the decoded bitmap
survives) while the page, its code and the snapshot stay `no-store`, so a reload still shows an edit.
The same reasoning covers the two other things a reader clicks: a size chip rebuilds the columns only
(the rail's tiles and pictures survive it), and **choosing a combination rebuilds neither the list nor
the rail** — it toggles the lit card, re-reads the three figures and replaces the panel, because
thirteen cards' art re-parsed for a change of highlight is the most expensive thing a reader can ask
for and the thing they ask for most. In the headless harness the swap went from a 21 ms median to 13 ms,
a size change from 16 ms of innerHTML to 6, and a card pick to 5–6 ms with the card nodes untouched;
the browser's half — no re-decode of the gem rail, no repaint of the full-window backdrop — is the
larger one, and the smoke test asserts the rail's and the cards' nodes survive their clicks, since a
redraw leaves no trace in the markup.

The app had the same shape of problem from the other end. Its card list was a plain
`IReadOnlyList` replaced in one assignment — which did spare the stack a layout pass per card, but
meant that every size chip, every gem pick and every swap back destroyed ten to thirteen card view
trees and built ten to thirteen more. A card is a border, a grid, two images, eight labels and two
chip rows; rebuilding them is the spike felt when a fat **Large** tab opens. Both lists now keep
their rows: `Combos` and `TopNotables` are `ObservableCollection`s that are never reassigned, and
`ComboItem.Apply` / `LeaderItem.Apply` re-point a row at a new combination and tell its bindings
**only what moved** (a row that re-set its two art bindings would have the file read and decoded
again, which is most of what the pooling saves). The chip row is kept when the notables are the ones
the row already prints, so a nested layout is not rebuilt either. The published property names are
read off the type once by reflection, so a property added later is announced without anyone
remembering this file.

The ranking is rebuilt with every pick and every size chip — it has to be, since it is in the
inspector panel that stands beside the list — and pooling is what makes that affordable rather than
deferring it. Deferring is the trap: the panel is the Cluster Jewels screen's right-hand column, not
the meta pane, so a rebuild gated on the meta pane leaves the panel with its header and no rows under
it, which is exactly what one cut of this shipped. `tools/check_reuse.py` guards all of it — a
`Combos = ...` assignment, a list typed as a plain `IReadOnlyList`, an `Apply` that announces nothing,
a ranking gated on a pane or cleared before it is rebuilt, a cap that counts the rows on screen
instead of the rows being built, and the hover card's cache and delays each fail the gate.

The hover card was the same problem wearing a different hat. Every time the pointer entered a row it
threw away the floating jewel card — head, eight labels, the hairlines, the tag row, the art, and a
border carrying a 90px shadow — built the new one, and then measured it, which is a full layout pass.
Dragging the pointer down ten rows did that ten times in a few hundred milliseconds: the freeze that
came with moving quickly. Three things changed. The card is built once per jewel and kept (`Kept` 20,
cleared on a palette change, since a built card has already taken the tag chips' colours), and its
height is remembered beside it. The build waits for the pointer to rest 120 ms on a row, so a sweep
across the list builds nothing at all, and leaving a row waits 90 ms so the 6px gap between two rows
does not blink the card out and back. And moving inside a row does no work at all: the card is placed
from the row's own rectangle, which does not change while the pointer is in it. The hover glow the
rows themselves wear is built once and worn again rather than rasterised on every crossing.

### Shell and tabs

One window, one bar. The top strip carries the wordmark, the five destinations as pill tabs, a
hairline, the gear, and one filled SYNC — five destinations, not six: the study has no ladder
screen, and the ladder is a column of numbers behind the cluster-jewel analysis rather than a page
of its own. **Clusters** and **Watcher's Eyes** are working screens; **Rare Items**, **Flasks** and
**Economy** open onto a line that says what will live there, over their own plate.

The bar has no background of its own. The plate stack runs the full height of the window — the
graded painting, the palette's accent washed into it, the notable and modifier hues giving it a
temperature, a halo, the field that is solid behind the words and thins to the right, and the
vertical scrim — so the chrome above the cards is the same material as the room behind them. The
plates are graded offline by `tools/make_plate_grading.py` with the study's own filter chain
(grayscale .86, saturate .9, contrast 1.04, brightness .95), because MAUI has no filter on an Image.

SYNC is a `Border`, not a `Button`, and that is deliberate: a Windows button brings its own border,
grey hover wash, pressed tint, focus rectangle and minimum size, and the study's pill has none of
them. A Border takes the gradient, the 999px radius, the accent ink and the accent glow exactly, a
tap gesture gives the click back, and the busy state steps the whole pill back to 45% rather than
turning it into a grey system control.

Everything answers the pointer, as it does on 8081: a combination takes the accent edge, the
brighter glass, the accent's glow and two pixels to the right while its jewel card hangs out over
the inspector; tabs and size chips fill with a translucent white; skill picks lift a pixel; notable
rows, routes and the footer runs step up to the text colour; the gear turns 60 degrees.

Movement is the stylesheet's, not an approximation of it. Changing destination **cross-fades the
plate** over 450ms on a cubic-in-out curve, so the room changes rather than a picture being swapped.
It is six layers, not one — a painting per destination, all of them loaded once by the frame and
never re-pointed, with only opacity moving between them, which is exactly what the study's
`.a-photo img[data-plate]` stack does. (Driving one `Image` and swapping its `Source` is what makes
a background blink at the end of a tab change: for a frame the decoder has nothing to draw, and it
picks the worst moment to say so. `tools/check_xaml.py` fails if a plate stops being a layer of its
own.) A combination's bar **grows** out from its left edge over 0.9s on a cubic curve
from a zero length — 0.7s for the notable rows, 0.6s for the selected one — so the numbers read as
being measured rather than as already settled (`Behaviors/GrowInBehavior.cs`). The gear in the bar
turns a quarter of a second rather than snapping, because a DataTrigger can ask for 60 degrees but
cannot animate it, and a value that arrives here is eased into place (`Behaviors/RotateOnChangeBehavior.cs`).
Hover and press are eased too: lift over 90ms, scale over 140ms, return over 110–160ms.

### Visual language

The UI is the **Atrium** direction from the design study on 8081 — the app's own look, not
poe.ninja's: a cinematic cover rather than an admin panel. Full-bleed splash art sits behind
everything, one painting per destination; a 64px bar carries the wordmark, the destinations as
pill tabs and one filled SYNC; the screen is a wide main column over one glass inspector panel on
the right; a 30px footer states the snapshot's counts. Titles are large and letterspaced caps are
small, numbers are tabular and set big (38px), cards and panels sit on 12-14px radii, and the
palette's accent appears exactly three times per screen: the selected thing, the primary action,
and the value the eye should land on.

Type is the study's own, and it is bundled. `preview/designs/designs.css` states its interface
font as `"Inter", "Segoe UI", system-ui, -apple-system, sans-serif` and sets weights at 400, 600 and
700; the app ships Inter (`Resources/Fonts`, three weights, each registered as its own family so
nothing depends on the platform's weight matching, OFL licence in `FONT-LICENSES.txt`) rather than
hoping it is installed. Shipping is the part that goes wrong quietly: a `.ttf` in `Resources/Fonts`
is a file on disk until the project names it, and a registration pointing at an unsent file leaves
every label in Segoe UI with no error anywhere — on Windows the font registrar throws
`FileNotFoundException`, MAUI logs it and moves on, and the UI is merely *almost* right in a
narrower face. So each face is its own `<MauiFont>` item rather than a glob (a glob that matches
nothing is the failure being guarded against), and a second item copies the same three files beside
the executable — because the SDK's font target puts them at the root with
`CopyToPublishDirectory` only, which fills a package and fills `dotnet publish` but leaves the
**build output** empty, and this app is unpackaged (`WindowsPackageType=None`) and runs from there.
That is why the fonts survived several passes of "the item is definitely there": it was.

Being there is still not enough, and that took a fourth pass to learn. For an alias MAUI builds the
URI `ms-appx:///Inter.ttf`; on unpackaged Windows there is no package to resolve that against, so the
request fails and the text stack substitutes the system face — silently, per call, with the file
sitting in plain view. Win2D's `CanvasFontSet` throws in unpackaged apps as well, so even the
family-name lookup inside MAUI fails quietly. The form unpackaged Windows does understand is a bare
relative name, `Inter.ttf#Inter`, resolved against the folder the executable is in — the same folder
the copy above fills. `Platforms/Windows/UnpackagedFonts.Register()`, called from `MauiProgram` under
`#if WINDOWS`, appends to MAUI's own `Font` mapping for labels and buttons and sets that family after
MAUI has set the one that cannot load; for a formatted label it walks the runs too, because a span's
font is mapped on its own and would otherwise put the system face back inside the sentence.

`tools/check_csharp.py` fails if that registration call disappears, if a `<MauiFont>` alias has no
entry in the map, or if the map stops building the `file#family` form; `tools/check_xaml.py` fails if
any `.ttf` in the folder is not an item, if the output copy goes missing, or if a face's own family
name (name ID 1) has drifted from the alias the app asks for — the platform matches the string after
the `#`, so a rename would load the file and use none of its glyphs. And the app no longer relies
on the eye: `Diagnostics/FontProbe` reports through the footer — **"Inter not in build"** when a face is
missing beside the executable, **"Inter not applied"** when the files are there but no view was ever
given the family — and says nothing when the typeface is live, writing what it found to the Output
window instead. Weight is chosen by family and never by `FontAttributes`: all three faces declare one style each, so
asking a 700 face for Bold is a request to embolden outlines that are already bold — the smeared,
too-heavy type the app used to show on the wordmark and the size chips, while a 400 face wearing the
same attribute was faux-bolded into something the stylesheet never asked for. `tools/patch_font_weights.py`
makes the files tell the truth as well (`usWeightClass` 400 / 600 / 700 instead of 400 three times),
and `tools/check_xaml.py` refuses any `FontAttributes` in the app's XAML.

Tracking is the stylesheet's numbers in the stylesheet's unit — `.22em` on the kicker, `-.04em` on the
title, `.16em` on the stat labels — because a size-dependent quantity stated in pixels is a bug that
survives every other kind of review. It did not start out that way: the app carried the em value
converted to pixels at each style's own size (-1.84 for the 46px title), which is the same number
until something converts it. MAUI's Windows handler does: `CharacterSpacingExtensions.ToEm` is
`(int)(pt * 0.0624 * 1000)`, a coefficient of 1/16 that assumes every label sits at a 16px em and
never consults the font size. The title arrived at -.115em instead of -.04 — 5.28px of pinch per gap
where the study has 1.84, nearly three times too tight, and it read as "the letters are too close"
while size, face and weight were all exactly right. Measuring the rendered title's ink width over its
cap height gave 17.06; the same string in Inter SemiBold at -.04em gives 21.32, at -.115em 17.71.
So `Platforms/Windows/EmCharacterSpacing.Register()` overwrites the platform value with the em value
in thousandths, which is the platform's own unit, and `tools/check_xaml.py` now refuses any
`CharacterSpacing` past one em as the pixel value it would have to be. The only
non-Inter face in the app is Segoe MDL2 Assets for the single gear glyph the study draws as SVG.

Path of Exile's own colours are still used where they carry meaning (mod text in magic blue,
unique items in orange), and cluster jewels use tile-framed icons instead of text labels.

Surfaces are translucent: the page is a lit room (three soft coloured lights over near-black,
fixed behind the content) and the cards are glass over it - a diagonal gradient at ~70% opacity,
a backdrop blur, a 1px highlight along the top edge and a soft drop shadow. Controls are outlined
objects with their own gradient and a shadow, buttons lift a pixel and brighten on hover, pills
glow green when selected, and lists rise into place 10px with a short fade. The MAUI app carries
the same treatment through a palette dictionary built in code (gradient brushes for cards, panels,
page and buttons) and `Themes/Styles.xaml` (shadowed gradient cards, outlined gradient buttons),
with `Behaviors/RiseOnLoadBehavior.cs` for the entrance animation.

Every skill, cluster jewel and class is identified by its real in-game artwork rather than a
label, so the interface reads as pictures with captions rather than text with decorations.

The size row opens with **ALL**. The four sizes are a filter over one list rather than four modes, so
the chips read `ALL 41 · LARGE 12 · MEDIUM 19 · SMALL 10` with the counts of what is actually in the
list, ALL folds the three sizes together in the order the sampled builds rank them, and the heading
under it follows the chip — "All cluster sizes" or "Medium combinations" — rather than claiming a
size the list does not hold. The row never wraps: four chips are the whole vocabulary, and a filter
that reflows on a narrower window is a filter that moves under the pointer. The skill picker is every gem, wrapped under the panel
and laid out in the study's tiles — a 34px rounded square with 26px of art fitted inside it, never
cropped, the chosen one first. It wraps rather than running off the panel or stopping at eight: it is
the only way to reach another skill, so a shorter row would be a shorter app.

The wrapping is `Views/Controls/WrapPanel`, not a `FlexLayout`. A flex line's cross size comes from
the container rather than from its children, so the 34px tiles were arranged about 13px tall and drew
as arches with no bottom edge — the stroke was clipped to the box they were actually given, and every
gem looked chopped. Pinning `AlignItems` and `AlignContent` to `Start` did not change it, which is the
tell that the flex algorithm, not the alignment, was deciding. `WrapPanel` measures each child with
the available width and unconstrained height, breaks the line when the next child does not fit, and
arranges every child at the size it asked for; its own height is the sum of the lines it produced.
`tools/check_xaml.py` fails if a wrapped `FlexLayout` reappears in the panel.

The row under the skill title is one chip per class that plays the skill, best share first, capped at
three as the study caps it. It used to be one pill fed by a single class string and a single portrait,
which is how it came to render an empty rounded box beside `Slayer · 5%`: the top class had no art, the
image went missing, and the classes behind it were never drawn at all. Each chip now always prints its
class — only the portrait is conditional — and the hover carries the figure that makes the percentage
mean something, `Slayer · 34% of this skill's builds` (the study's `.a-cls` `title`). The character chip
beside them is the picked combination's own build, `SLAYER · LVL 97` in the caps face, and it is hidden
rather than emptied when nothing is picked. `tools/check_xaml.py` fails on the old single-class bindings,
on a row that stopped repeating over `SelectedSkillClassChips`, on a chip whose name is conditional, and
on a tooltip that lost the words "of this skill's builds".

The two pill rows in that header have been measured twice. They shipped a size too small — `.a-size` at
9px in a 5/9 pill and `.a-cls` at 11px in a 21px portrait read as hairlines beside a 46px title — so
they went to 11px in a 7/12 pill, 16px over an 11px caps line, 13px over a 26px portrait, spaced 8/12.
Then they were asked for 10% less, because at that size the two rows crowded the title: the study now
states 9.9px in a 6.3/10.8 pill, 14.4px over 9.9px caps, 11.7px over a 23.4px portrait, spaced 7.2 and
9/10.8, and every one of those is the earlier number times 0.9 rather than a fresh guess. The app
carries the same numbers (`ASizeChip`, `ASizeLabel`, and the title row in `ClusterView.xaml`),
`tools/check_xaml.py` compares them against `designs.css` so the two cannot drift, and
`tools/designs_check.js` derives the meta row's height from those rules instead of the 34px constant it
used to assert against.

The combination cards went the other way: 10% bigger, so 54px art became 59.4, the title 14 became 15.4,
the share 26 became 28.6, the notables 10 became 11, the padding 15/9 became 16.5/9.9 in a 13.2 radius,
and the art column 59.4 wide so the picture and the frame around it grow together — a 54px frame around
a 59.4px picture is a clipped picture, which is one of the things `tools/check_xaml.py` now looks for
(`check_cards`, next to the chip comparisons, both read out of `.a-card*` and `.a-size`/`.a-cls`). The
cost is visible in the study rather than the app: at 1280x720 four cards now use 584 of the sheet's
592px where they used 559, so the mock's spare room is 8px and `tools/designs_check.js` guards 6
instead of 12. The app is not tight — its list scrolls — so the guard is a property of the study.

A class name the build has no portrait for used to lose its face entirely — Reliquarian (3.28) and
Luminary (3.29) are Scion's, added after the last art drop, and their chips showed a name with no icon
at all. `Palette.BaseClasses` (mirrored as `BASE_CLASS` in `preview/model.js`) knows which class every
ascendancy descends from, so a name the build has no plate for falls back to its class's portrait while
the label still names the ascendancy; a name in neither table still prints its text, because only the
portrait is conditional. That fallback is a safety net, not a solution, and it was the wrong answer for
these two for a while: drawing them by hand was worse, and calling the Scion's face their portrait was
worse still — the game gives each of them its own. Both now ship the game's own art (see *Artwork*
below), so every ascendancy in the map has a face of its own and the fallback waits for whatever the
next league adds. `tools/check_ascendancy_art.py` fails if the two name lists disagree, if a listed name
has no file in either folder, if the sizes stop matching, if a fallback names a class with no portrait,
or if a portrait sits in either folder that no ascendancy or class claims.

Then the same row's figure was the wrong colour one hover later. `HoverBehavior` brightens a label to
the palette's text colour under the pointer and then puts back whatever `RestingTextKey` names — and on
that label, and on the crafting card's target, the key named was `AccentSoft`, which is not what either
of them wears (`Percent`, `Highlight`). So the first hover turned the share white and it stayed white
for the rest of the session, in every row and on every crafting target: the study never does this, since
`.a-notrow b` is accent-soft in its own rule and only `:hover` moves it. Both now rest on the key their
own style states, and `tools/check_xaml.py` reads every label that carries a `HoverBehavior`, resolves
its colour through its own attribute or its style chain, and fails if the restore names a different key
or none at all.

Then the unique jewels were only names. `Voices 21` and `Megalomaniac 34` sat in the panel as text in a
pill, which is the one place in this app where a reader is looking at an item and cannot see it — the
combination cards above them each carry the jewel's picture. Both are cluster jewels but neither wears
the base art: Voices is a large cluster jewel with three sockets (**purple gem, two gold rings, three
orbs**) and Megalomaniac a medium one with three notables (**the blue crystal ring**), and the game
gives each its own icon. That table is `Palette.UniqueArt`, mirrored as `UNIQUE_ART` in
`preview/model.js`; a unique it does not name keeps the text-only chip it had, and a rolled jewel keeps
the cluster base art.

The first cut of this put the icons on the chips only, and a chip is one of four places a jewel is
drawn. The item card — the floating card that names **Megalomaniac / MEDIUM CLUSTER JEWEL** over its
mods and notables — still painted the medium base plate, and so did the combination card's art and the
preview's tooltip: `JewelCard.IconSource`, `ComboItem.SizeImage`, `.a-cardart`, `.a-tipjewel` each asked
for an image *by size*, and a size is exactly what a unique cluster jewel is not. There is now one
function that answers the question: `Palette.ImageForJewel(size, itemName)` in the app and
`jewelIcon(size, itemName)` in the preview (and `jewelArt()` in the study's mock), each returning the
jewel's own icon when the item is a named unique and the base plate otherwise. Every surface that draws
a jewel asks that function, so there is no second place to forget.

`tools/check_unique_art.py` holds the whole thing together — the two tables must name the same jewels,
each name must have a file in both folders, an icon below 64px is a thumbnail rather than art, the
panel's chip must still bind `IconImage`, the item card and the combination card must both go through
the shared function, and the row must follow the size selector.

That last check has a second half, and it is why the browser preview looked stale the moment the icons
landed. The row is the *current size's* uniques — the app builds it from the combinations on screen,
and `ShowAllSizes` concatenates the three — but the preview had it pinned to medium. The panel's
landing state is a skill whose only unique is a large jewel, so picking **Large** listed Voices in the
app and said "none sampled" on 8080: the icons had shipped, and the one size with a jewel to show was
the one size the row refused to read. It now follows `state.size`, and the empty state explains itself
instead of sitting blank — `none at medium`, with `it runs one at large` in the tooltip, in the
preview's chip and in the panel's own label (`UniqueEmptyText` / `UniqueEmptyHint`), so a reader who
picks the wrong size learns where the jewel is rather than deciding the page is old. The smoke test
walks that exact path — Molten Strike at medium is empty and says which size isn't, at large it lists
`Voices 7.7% ← unique_voices.png`, Ice Nova at medium lists `Megalomaniac ← unique_megalomaniac.png` —
and restores the skill and size it found.

The notables ranking put a sentence where the study puts a number. `LeaderItem` carried "Dagger pool ·
weight 240" into the column `designs.css` gives 36px — the one the study fills with the share of builds
— so every row was clipped mid-word and the panel read as a column of stumps: "Dagger", "Armou",
"Elemer". The row now states exactly what the study states, name / bar / share, with the bar drawn at
the same share (`--p` in `designs.js`) instead of scaled to the leader, and the sentence moved to the
row's tooltip, titled the way the preview titles its rows (name · size · builds) with the pool and its
weight appended. `tools/check_xaml.py` compares the row's two fixed columns and their gap against
`.a-notrow` and fails if a longer field is printed in the figure's column or if the tooltip goes
missing. A share is printed by three surfaces — class chips, this ranking, the unique combos — and by
the browser preview, so the rule (a whole number from ten up, one decimal below) now lives in one
place, `DpsFormatter.Share`, with a test apiece for the rounding and for the width of the widest figure
the column can hold.

That ranking was also answering the wrong question. It listed the league's most-used notables — across
every skill in the sample — under a panel that is about one gem, so the rows named notables that
skill's builds never run ("Exposure Therapy · Medium · 94 builds" beneath an Ice Nova panel, whose own
builds run Blanketed Snow and Eye to Eye). Each skill's profile now carries its own ranking
(`SkillClusterProfile.Notables`, built by the same `BuildNotableStats` the league list uses, so the two
cannot drift in method) and the panel prints that; the share is over the skill's own sample, and the
row's tooltip says so with its build count. No skill selected falls back to the league list, and a
skill with no cluster sample shows no ranking at all — the header goes with the list rather than
sitting over a gap (`HasTopNotables`). `MetaAnalyzerTests` pins the distinction: Sadist is 100% of
Molten Strike's three sampled builds and 100% of the league's three characters that wear a cluster
jewel, while the fourth Molten Strike character — outside that skill's tracked ladder rows —
contributes to neither. In the preview,
`buildProfile()` carries `notables` and `notablesHtml()` ranks the selected profile's; the smoke test
reads the seven rows and checks them against the profile's own list, which the league list fails.

It follows the size chips too, which it did not at first: the panel's chips re-scope the combination
list but the ranking kept printing every size, so **Large** showed medium notables above a list of
large jewels. `RebuildTopNotables` now filters on `CurrentSize` (all three when the All chip is on) and
runs from the chip handler as well as from the pick, and the preview filters on `state.size`. In the
demo, Molten Strike reads Cooked Alive / Feed the Fury / Exposure Therapy / Martial Prowess / Smite the
Weak / Devastator / Fettle with All, four rows with Large, three with Medium and two with Small.

### The line under a card's mods

A combination card writes three lines under its name: the cluster's own modifier, a faint gear line,
and the bar. The gear line used to lead with the size — `Medium · 4 passives · 18 builds` — which is
the one thing the card already says three times: the plate beside the name is the size's art, the tab
the card sits under is the size's tab, and the bar is tinted with the size's colour. It now leads with
the jewel's item level (`iLvl 84 · 4 passives · 18 builds`), which is what a crafter reads the line
for: it decides which pools the base can roll, so it is the number that says how hard the jewel was to
make. The level comes from the combination's representative jewel (`ClusterJewel.ItemLevel`), is left
out when a snapshot predates the field rather than printed as a dash, and `DisplayItems.SizeLabel` —
the property that only that line read — went with it. The preview's card already led with `iLvl`; both
surfaces now print the same first two parts, and `check_shares.py` fails if the size comes back or the
level leaves.

### The whole gem's notables, under that one

poe.ninja draws a passives card over the builds of one skill, and that card answers a different
question from the ranking above it: not "what do these builds roll on a medium jewel" but "what do
they run at all". The panel carries both, the second under the first. It is titled with what it
covers — `MOST USED NOTABLES (ALL MOLTEN STRIKE OF THE ZENITH BUILDS)` — and every figure in it is
the site's own count: that notable, out of every build of the gem in the league, not out of the
twenty-odd this app samples.

That was not true at first, and the difference is the point. The card used to divide its rows by the
sample it had read (`BuildsWithJewels`), so a notable five sampled builds ran read as 25% beside a
league of thousands. The numbers were never ours to compute: the search response that grades each
skill already carries the site's aggregates beside its ladder rows — one bucket per filter category,
counted over everything the query matched — and a query filtered by `skills=` is a whole-gem census.
`LadderNotables.Read` finds the passives bucket rather than trusting an id the site may rename: it
resolves each bucket through its dictionary and keeps the one whose entries are names the cluster mod
tables know (`NotableWeights.Knows`). The app lends that predicate to the crawler from its composition
root, because the tables live beside the item card, not in Core. Nothing extra is requested, no
character is opened, and `SkillStat.LadderNotables` / `LadderBuilds` carry the result into the panel
and into the snapshot. When the site publishes nothing for a skill the card falls back to the sample
it always had, and the scope line under it says which bench that is — it always names one.

An older snapshot has none of these counts at all, and a quick sync never asks per skill, so picking a
gem whose counts are missing reads them for that gem: `SyncService.ReadSkillNotablesAsync` asks the
site's own **page** first, and only falls back to the search API. The order is the fix for a long
detour. The API pins a builds query to a version hash, poe.ninja retires that hash the moment it
re-snapshots — daily — and the answer is a bare 404, so the census could never complete from a
snapshot more than a day old, and every version the catalogue advertised turned out to be the same
retired hash. The page has no version to go stale: it is the table the reader sees when they open the
site and pick a cluster size from the dropdown.

`NotablesPageScraper` reads that table without assuming a shape. It walks the page's words and, where
a run of them spells a name the notable tables know, takes the first figure after it — a percentage
multiplied by the page's own "1,437 builds" line, or a count printed outright. Rows are separated by
the next name rather than by a fixed window, so a row with no figure cannot be credited with the next
row's. When the table only appears once a size is chosen, the app follows the cluster links the page
itself contains (two at most) instead of guessing a query parameter, and the log lists the candidates
it saw. That is how this stayed broken for so long: a guess at the route, then a guess at the version,
then a guess at the bucket, each one silent in the same way.

When the page yields nothing either, the app writes the markup to `diagnostics/` beside the report and
says so in the footer. The card then prints "of the 1,437 builds this gem has on the live ladder"
rather than the sample's denominator.
Once per gem per run, never for the demo, and never an error banner — the ranking above the card is
right either way.

If nothing comes back the panel says so in the footer, because a card that silently keeps the sample is
indistinguishable from broken arithmetic. Every such read writes its response beside the snapshot as
`diagnostics/<stamp>-ladder-notables-<gem>.txt` — every bucket's id, dictionary, entry count, how many
entries the app recognised, the first few names and the verdict — with the raw payload next to it when
nothing was usable. It is written on success too: "no file at all" and "a file that says the site sent
nothing" are different bugs that look the same in the panel. Settings ▸ Data folder ▸ OPEN opens the
folder that holds it. Under a debugger the same lines go to the Output window as well — the crawler's
log is mirrored to `Debug.WriteLine` with a `[forever-exiled]` prefix, and the census read prints its
whole bucket report there, which is where it gets read. Every interaction says what it decided: one
`snapshot:` line at startup (name, version, how many gems already carry a census), one `select:` line
per gem picked, one `census:` line saying asked or skipped-and-why, and one `notables:` line per
panel rebuild naming the bench the all-gem card took (`ladder=true ladderRows=87` or
`ladder=false sampleBench=17`). Hovering the rail never asked for anything — the census is the picked
gem's, and picking is a click.: a status strip cannot hold a bucket list, and
the interesting messages arrive when nobody is watching it. That is what tells
"the site sent no passives for this query" apart from "the parser lost the bucket's dictionary", and it
is how the reader gets fixed rather than guessed at. Names are the other half of it: a passives bucket
may key a node as `storm_drinker` or `affliction_notable_storm_drinker` where the item text says
"Storm Drinker", so `LadderNotables.Displayable` reduces every spelling to the readable one and
`NotableWeights.Knows` compares them case- and separator-blind. Until it answers, and whenever the site publishes nothing, the fallback says
**sampled**: `of the 17 sampled builds wearing a medium cluster jewel` against the ladder card's
`of the 1,437 builds this gem has on the ladder`. Without that word the same sentence covered a bench
of seventeen and a bench of fourteen hundred, and the smaller one read as a wrong answer rather than
as a different population.

In the demo, Molten Strike of the Zenith reads Cooked Alive 77%, Feed the Fury 77%, Exposure Therapy
69%, Martial Prowess 69%, Smite the Weak 46%, Devastator 38%, Fettle 38% — of the 1,114 builds the gem
has on the demo's ladder, where the sample only ever held twenty-two.

The card follows the size chips, which it also did not at first. The site's counts carry no size: it
counts a notable once per build and never says which jewel it was rolled on. So the chips narrow the
*rows* to the notables whose base can roll on that size (`NotableWeights.SizesFor` — the union of the
sizes of the pools the notable belongs to), while the bench stays the gem's whole ladder, because
there is no size-split of those counts to divide by instead. A notable that can roll on every size —
most life notables — legitimately appears under every chip; a cold-damage notable appears under Large
alone. In the demo, Ice Nova of Frostbolts reads Blanketed Snow 85%, Eye to Eye 77%, Cold to the Core
69%, Repeater 62%, Snowstorm 62%, Deep Chill 54%, Fettle 31% on All — and on Medium only Eye to Eye,
Repeater, Deep Chill, Streamlined and Exposure Therapy, because the cold ones are large-base pools.
The per-notable `sizes` array in the weights JSON is *not* this: it lists all three sizes for all 291
notables, which is the base table's shape rather than the pools'.

The select is gone. It held exactly one entry — Cluster — because cluster jewel notables are the only
kind the snapshot indexes; tree notables, keystones and masteries never arrive, as the character
payload carries items and not the passive tree. One option behind a chevron is a menu pretending to be
a choice, so both surfaces dropped it (`check_shares.py` fails if a `PassiveKind` selector or an
`.a-passkind` comes back). Both rankings share one row `DataTemplate` (`NotableRow`), so the
name/bar/figure row and the tooltip that counts it out cannot drift apart. The preview mirrors the card
with `.a-allnots` and `gemRanking()`, and the smoke test checks the figures against the snapshot's
ladder counts, checks that no select is drawn, and walks the three chips to prove each one lists only
notables that can be rolled on it.

### Why the shares add up past 100%

A card counts the builds that run its combination, and a build can wear more than one jewel of the
same size — two large clusters with different notables is an ordinary endgame setup. That build is a
build behind both rows, so the column is not a partition of the bench and summing it overstates what
it is. The sample proves itself: 19 Lightning Arrow builds wear a large jewel and the six cards behind
them hold 25 builds between them. The header says so, but only when the sample has such builds
(`ComboHintText` appends `· a build can wear more than one, so the shares add up past 100%` when the
chip's combinations add up to more build-instances than the bench; the preview's `benchLine()` reads
the same rule off `profile.Large/Medium/Small`). On a sample where everybody wears a single jewel the
clause is absent, because there it would be noise. The notables ranking needs no such note: a build
contributes one row per notable it rolls, so its shares were never a partition of anything.

### What a percentage is a percentage of

A share on this screen is of the **builds that run a jewel of the size being shown**, not of every
build in the sample. A player with no medium cluster jewel was never a candidate for a medium
combination, and counting them made five players who all run exactly the same jewel read as 10% each:
two of nineteen. `CountAdopters` builds that bench once per profile (`SkillClusterProfile.BuildsUsing`,
`BuildsWithJewels`), `BuildCombos` is handed it as its denominator, and `BuildNotableStats` uses the
same one per size. On the All chip both the cards and the ranking are of the builds wearing any jewel
at all, so a panel never mixes populations: with ten of thirteen sampled builds running a medium
jewel, nine of them on Cooked Alive + Exposure Therapy, the card reads 90% and the ranking's Cooked
Alive reads 100% — and the four combinations of the Large chip add up to the eleven builds that run
one.

The bench is **said out loud**, because a 90% beside a league total of 4,195 reads as a share of the
league otherwise: the list header prints `10 of 13 sampled builds run a medium cluster jewel`, the
panel prints `of the 10 builds wearing a medium cluster jewel` under the ranking's caption, and every
row's tooltip counts its share out (`Cooked Alive · Medium · 10 of 10 builds wearing a medium jewel`),
and the picked combination prints `90% of the builds wearing a medium cluster jewel` under its char
line — the panel's only percentage, said with its bench for the same reason.
The bars are drawn at the figure beside them on both surfaces — the study's own mock draws its cards
that way, and the app had been scaling bars to the leader under absolute percentages; and both
figures go through `DpsFormatter.Share`, so a card and a row can no longer spell 2-in-19 as two
different numbers. `MetaAnalyzerTests` holds the rule from the Core side
(`A_build_with_no_cluster_jewel_is_not_in_the_denominator`), `preview_smoke_test` recomputes every
card's and row's figure from the model's own counts, and `tools/check_shares.py` fails if either
surface stops printing the bench or starts scaling a bar to the leader again.

Scoping it also made a flaw in the row visible: the list is keyed by size as well as name, because a
notable can be rolled on a large jewel and on a medium one, and the row prints name / bar / share with
nowhere to say which — so a skill showed "Wicked Pall 54%" twice and looked broken. Both surfaces print
one row per notable now, keeping the stronger entry (its tooltip names the size), which lets the seventh
slot go to the next notable instead of to a duplicate. The smoke test finds a skill whose top seven
repeat across sizes, checks the rows against the de-duplicated list, and fails on the old behaviour.

Adding a parameter to a constructor is invisible until something calls it, which is how this stretch
landed three CS1503s in two files — one of them a file the change never touched. `tools/check_csharp.py`
now counts: for every constructor the tree declares it records the argument range (defaults widen the
floor, `params` removes the ceiling) and checks every `new T(...)` against it, so a signature that moves
without its call sites is a named file and line rather than a build round trip.

The same stretch added a parameter and forgot a *callee*: `ReadAsync` took `rails` and `minRows`,
handed them to the method that settles the page, and that method's signature still ended at its
cancellation token — so `BrowserPageReader.cs:267` reported `The name 'minRows' does not exist in the
current context`, twice, with the file parsing cleanly and every gate green. A name that exists in
*some other* method of the file is exactly what no grep-shaped check finds, so `tools/check_csharp.py`
reads the tree: it collects every parameter name the file declares, then for each method takes the
names it has — its own parameters, its locals, its pattern designations, its tuple deconstructions,
and everything a lambda or local function can see from the method it is nested in — and reports the
first identifier in a body that belongs to nobody. Members, named arguments (`dictionary: "gem"`) and
`x.name` are not references to a local, so they are not leaks. The pass is meant to be silent on
correct code: a warning that cries wolf on the tests is a warning nobody reads.

A class chip's percentage is a share of the builds we hold for that skill, so the denominator is the
number of ladder rows that name a class — not the skill's league-wide build count. The latter is what
shipped, and it read `Slayer · 5%` for a class poe.ninja puts at 34%: the ladder returns a page of
builds, so every share was divided by a population roughly seven times larger than the sample, and the
shares could not add up to 100 while the label said "of this skill's builds". `ClassShares.From` does
the arithmetic in one place and `ClassShares.Repair` re-derives the figures from the counts when a
snapshot saved by an older build is loaded, so a cached league reads correctly without a re-sync; the
preview's `repairClassShares` is the same repair, because 8080 draws whatever cache file is dropped
into `data/`. `tools/check_csharp.py` fails if the shares go back to the league-wide denominator, and
`tools/preview_smoke_test.js` checks that every skill's shares add up to 100 and that a snapshot saved
against the league count is repaired to 66/34.

A notable's name arrives inside the item text's markup. PoE writes `[id|Name]`, `[id]` when it has no
display name to offer, and — since poe.ninja changed — `[id]Name`, an id link followed by the name. The
parser understood the first two, so the third rode into every combination title as
`[affliction_notable_ancestral_echo]Ancestral Echo`, and the lookups that go by name (the notable's
effect text, its weight in the pool) all missed. `ClusterJewelParser.ReadableName` now reduces all three
to the readable half and collapses the whitespace a stripped token leaves behind; `NotableNames.Repair`
does the same to the names already stored in a snapshot, on load, so an existing league reads correctly
without another crawler pass. `preview/model.js` carries `readableName` / `repairNotableNames` for the
same reason it carries the class-share repair. `tools/check_csharp.py` fails if the inline form stops
being handled, if the stored names stop being repaired, or if a cached snapshot stops going through the
repair; `tools/preview_smoke_test.js` fails if any rendered combination still shows a bracketed token or
if a marked-up name is not repaired to its readable form.

The frame is four files: `Views/MainPage.xaml` (the plate, the bar and the footer),
`Themes/Atrium.xaml` (the kit — titles, caps, stat values, chips, cards, the panel, the settings
rows), `Views/ClusterView.xaml` (kicker, size chips, the skill's title row, the three numbers, the
combinations as full-width cards with the jewel tooltip on hover) and `Views/PanelView.xaml` (the
selected combination, the skill picker, the notables ranking, the unique cluster jewels behind a
switch, the three crafting routes, the totals). Settings is a page of its own — General and Themes as underline tabs, three cards of rows, and the
study's two buttons at the foot; the second tab is the palette picker. The four destinations still being built
answer their tab, swap their plate and say, in one line, what will live there.
Class art is never a thumbnail inside a line of text: it gets the same tile footprint as the
skill gem it sits next to (40px in the rail, 30px in the ladder table, 78px in the skill
header), so a row reads as two pictures and a caption.

### Eleven palettes

The look is one layout with eleven palettes behind it: the green the app has always worn, and the
ten the design study draws — crimson, violet, azure, cyan, noir, neon, ember, rose gold, honey,
steel. They are picked in **Settings → Themes**, where each tile shows the palette's own seven colours
before you commit to it — field, panel, chrome, the chrome's light, the notable colour, the modifier
colour and the gold — and the plate behind the frame is re-lit in it.

Those seven are not typed twice: `tools/make_preview_palettes.py` reads them for the ten out of the
study's own gallery data, builds the green's in the same roles out of its tokens, and writes both
`Theming/ThemeSwatches.g.cs` for the app's picker and `preview/palettes.js` for the preview's, so the
tile you click in the app and the tile you see on 8080 are the same seven colours.

A palette is stated once, as nineteen tokens (field, panel, two line tints, four accent steps, an
ink for type on the accent, the secondaries, four type levels), and everything else is derived from
it: four surfaces, three line weights, glass, the scrim, the top-edge highlight and the eight
gradients the depth pass is built on. So a hue change cannot leave a card, a bar or a shadow on the
old palette — there is nowhere for one to be left.

Switching is live. The XAML layer names no colour: every colour and brush it asks for is a
`DynamicResource`, and `Theming/ThemeManager` swaps the one palette dictionary in the
application's merged dictionaries — the palette is the only owner of those keys, so the merge order
never decides a colour. The window repaints in place — no view is rebuilt, no selection
is lost, no flicker — and the choice is written to `settings.json` next to the other preferences,
so the app opens in it next time. The saved palette is installed in `App`'s constructor, before the
first page exists, which is why there is no flash of the default green on launch.

Two things do not follow the palette, on purpose. **Meaning** does not move with the theme: a cold
skill is cold, a rare name is yellow, a large cluster jewel is gold, a failure is red, in all
eleven. And **PoE's own art** does not: the item tooltip keeps the game's rarity language, because
recolouring it would cost the reader a signal they already know.

**Gold is one of those disagreements.** The study does not use gold the same way twice: atrium and
crimson carry it as the panel's heading and every value; noir has no accent of its own and leans on
gold for the kicker, the values, the percentages, the notable heading and the bars; cyan, neon, ember,
rose and honey spend it on exactly one thing — the line the eye should land on — and never on type;
steel uses it for the kicker and that line only; violet and azure keep it off the wording entirely.
Writing that by hand produced a noir with no gold at all, which is the one thing the palette is made
of, so nothing is inferred: `tools/make_theme_tokens.py` reads the study's own `.t-<palette>` rules,
notes which of the seven gold-bearing roles (kicker, values, secondary values, percentages, the
highlight line, the tooltip's heading, the bars) each palette actually colours with `--gold` or
`--warm`, and emits the seven answers as flags beside the tokens. `ThemeCatalog` then derives the
roles from the palette's gold: a flagged role takes the gold, an unflagged one takes the ordinary
text colour, and `--gold-soft` fills the secondaries. A palette cannot get the wrong gold any more
than it can get the wrong green, and adding a twelfth palette means teaching the generator nothing.

The token table is generated — `tools/make_theme_tokens.py` reads the study's `designs.css` and
writes `Theming/ThemeTokens.g.cs` — so the palettes the app ships and the palettes the study shows
cannot drift apart. The browser preview on 8080 wears them too, picked in the same place, and it is
drawn with the study's own stylesheet rather than a second implementation of it: ten palettes come
from `preview/designs/designs.css` unchanged, and the eleventh — the app's green, which the study does
not carry — is generated out of `ThemeTokens.g.cs` into `preview/atrium.css` by
`tools/make_preview_palettes.py`, along with the picker's list of tiles. `tools/check_themes.py` holds the rest: that every declared key is built and
every built key declared (a declared-but-unbuilt key is a control that paints transparent), that
type, muted type, the accent and dark ink on an accent fill clear their contrast floors in all
eleven, that the palettes are genuinely eleven different looks, that no view reaches for a palette
colour with `StaticResource` (which would keep the old palette after a switch) or hard-codes a
colour, and that the wiring — settings, startup, picker, active swatch — is connected.

**Builds sampled per skill is the tracked set.** Choose 20 in Settings and SYNC tracks the twenty
highest-DPS builds of every skill - not a fixed forty - so the badge on the hero card reads
"12 of 20", never "x of 40" beside a setting of 20. Changing the depth re-cuts that set on the next
SYNC; the settings pill says so.

The badge counts builds **inside that set and nothing else**. The snapshot keeps every character
ever read, so a deeper run from an earlier session can leave characters behind that have dropped out
of a skill's ranked builds; they stay on disk and in the snapshot's ladder rows, but they are not samples of the
skill any more. Counting them produced a numerator larger than its own denominator - "52 of 40" - and
they no longer inflate the combination percentages either. The invariant, tested in both the Core
analysis and the preview: `SampledBuilds <= TrackedBuilds`, always.

Sampling walks *down* a skill's list: a pass reads whichever tracked builds are still unsampled, so a
partial run tops itself up ("12 of 20" → "20 of 20") and stays put only when there is genuinely
nothing left. "Finished" now means "every build it tracks has been read", not "at least one has".

**The byline under a skill's name is the gem's tags.** The study draws
`${damage} damage · ${tags}` there — "Cold damage · Cold · Spell · Channelling · AoE · Duration ·
Projectile · Orb" for Winter Orb, in sentence case: the damage word is a phrase, not a section
label, and uppercasing it made it read as a stray tag from the line this one replaced — and for a while the app put the sample counts in that slot
instead, which read as a caption about the analysis where the design has a property of the gem. The
tags are data: a keyword rule would give Winter Orb its damage type and its area and never reach
Channelling, Duration, Projectile or Orb, and one plausible-but-wrong tag is worse than an empty
line. So `tools/build_gem_tags.py` extracts each gem's own `tagString` from PathOfBuilding's
`src/Data/Gems.lua` — 561 active skill gems, transfigured variants included, support gems dropped —
and writes it twice, to `src/ForeverExiled.Core/Resources/gem-tags.json` (embedded, read by
`Core.Analysis.GemTags`) and `preview/gem-tags.js` (read by the 8080 preview), so the app and its
mirror cannot disagree about a gem. `GemTags` matches by exact name first; a variant newer than the
table falls back to its base gem rather than to nothing, and a gem the table has never heard of
shows the damage type alone. The counts that used to sit in the byline moved to the BUILDS stat's
tooltip, where they qualify the number they are about. `tools/build_gem_tags.py --check` fails if the
two copies drift, and `tools/check_csharp.py` fails if the resource stops being embedded or the view
model stops asking for the tags.

Each skill row carries **two** numbers: the peak DPS of its best build (the figure the site's own
column shows, and what "by DPS" sorts on) and the average across the page of builds beside it. When
the site publishes nothing for a skill - some Vaal variants are measured under the gem they are
socketed next to - the row borrows the base gem's figures and says so ("peak · Reap") rather than
showing a dash over a skill the site visibly has data for. Class shares are computed from every row
a skill has, not only the graded ones, so a skill without a DPS column still carries its ascendancy
portrait.

Hovering any cluster jewel - in the combination list, the meta table or the global-leader card -
opens the item card exactly as poe.ninja prints it: a gold band carrying the rarity-coloured name
over the base type with the jewel's art pinned to its left, then centred blocks separated by
hairlines - item level, "Adds N Passive Skills" and the jewel sockets, "Added Small Passive Skills
grant: ...", one gold "1 Added Passive Skill is X" per notable, then each notable spelled out with
its own blue modifier lines and a row of coloured mod-tag chips - closed by the jewel art at the
foot. The game's "Place into an allocated ... Jewel Socket" instruction is left out: it is the same
seven lines on every jewel and tells a reader of a table nothing. The body is set in a serif face on near-black, every line
centred, and nothing else: no build counts, no DPS, no odds. The card is 348px wide - a
notable's modifier lines should wrap at most once - and it is measured before it is placed, so a
tall jewel flips above the pointer instead of having its last notable cut off by the window edge. The preview places the card against the frame
in `preview/atrium.js` — right of the row, flipped left near the edge, the same 316px; the app builds
the same card from the same model
(`ViewModels/JewelCard.cs` → `Views/Controls/ClusterJewelCard.cs`) and floats it under the pointer.
The modifier text comes from Path of Building's tree data (`preview/assets/notables.json`, 300
cluster notables, built by `tools/build_notable_text.py`), including the game's grey reminder text.

Every notable also carries its **spawn weight**. A cluster jewel base ("12% increased Fire
Damage", "10% increased Projectile Damage") rolls its notables from one pool, and each notable has
a weight inside that pool. Those numbers live on the **crafting** surface, where they decide the
cost - the card that prices a combination prints the pool ("Fire Damage over Time pool · 18
notables + 51 small-passive mods · 13,195 prefix / 14,150 suffix weight at iLvl 86") and, per
target mod, its weight and the odds of rolling it. The item card does not repeat them: on the site
the item card is the item, and the analysis belongs to the table beside it.

The pool is **not just the notables**. The generic small-passive grants every cluster jewel can
roll ("Added Small Passive Skills also grant: +3 to maximum Life") compete for the same affix
slot, and they carry most of the weight: 7,200 of that 13,195 prefix pool on a medium base. Leave
them out and a specific notable looks 2.4x more likely than it is, which is the difference
between an alt→regal chain costing 4.6K chaos and the 6.6K craftofexile.com reports. The numbers come from the game's mod data
via Path of Building's `ModJewelCluster.lua` + `ClusterJewels.lua` - the same `spawn_weights`
craftofexile.com reads - built into `preview/assets/notable_weights.json` by
`tools/build_notable_weights.py` and compiled into `Theming/NotableWeights.g.cs` by
`tools/sync_notable_weights.py`. Notables are only ever shown with the weight of the pool their
own jewel rolls from; the demo snapshot is regenerated so every jewel sits on a real base with
its notables drawn from that base's pool. Each notable also carries the game's **mod tags**
(`fire`, `ailment`, `elemental`...) - the tags fossils, harvest and influences key off - shown as
coloured chips wherever a mod is being priced. The tag
list is the site's vocabulary of leaf tags: the composite tags a mod-tag query uses
(`elemental_damage` is elemental + damage, `resource` is the parent of life and mana) are
dropped, because each of them always arrives alongside the tags that explain it. Doryani's
Lesson therefore reads *life, damage, elemental*, not five tags.
They are coloured by family, not printed as one grey row: warm reds for damage, one hue per
element, blues for mana and energy shield, greens for resistances, speed and poison. The palette
lives in `preview/assets/tag_colors.json` and is mirrored into `Theming/TagColors.g.cs` by
`tools/sync_tag_colors.py`, so the app and the preview paint a tag the same way. Colour is
decoration: no odds or cost number ever reads it.

Nine of the 291 notables carry `modTags = { }` in the game's own export — the mod genuinely has no
tags — so the card drew no chip row under them while every notable beside them had one, which reads
as a rendering fault. `DERIVED_TAGS` in `tools/build_notable_weights.py` names those nine, the tags
each one's stat text actually supports, and the words they come from; the JSON marks them
`"tagsFrom": "text"` so nothing pretends they are the game's own, and the generator refuses to write a
table with an untagged notable. Overwhelming Malice reads *critical, chaos, damage* (Unholy Might on a
critical strike, physical converted to chaos); Assert Dominance reads *area* (25% increased Area of
Effect). Five of the tags that fall out of that — area, trap, mine, warcry, totem — are mechanics the
game names for other mods and never for a cluster notable, so they join the colour table with hues of
their own. `tools/sync_notable_weights.py --check` and `tools/sync_tag_colors.py --check` fail when the
C# mirror drifts from the JSON, and `tools/preview_smoke_test.js` fails if any notable in the shipped
table is left without tags.

The ladder's column headers sort it: click a column to order by it, click it again to flip the
direction, and a caret names the column in force. Rank keeps showing each build's real ladder
position, so sorting by DPS does not renumber the league - it reorders the view of it.

### Lists stay cheap

The ladder holds a few hundred rows, each with a class portrait, a gem icon and seven cells. Two
things keep that from costing frames: the rows live in a virtualising `CollectionView` (only the
visible dozen exist as controls, so scrolling does not re-lay-out hundreds of them), and the rows
themselves are handed over as one freshly built list per filter change rather than appended one by
one to an observable collection - appending re-lays-out the whole stack per row, which is
quadratic. The same holds for the skill rail and the combination cards, and picking a skill whose
cards are already on screen does not rebuild them at all. The preview does the same job with `content-visibility: auto`, a rank lookup table
instead of `indexOf` inside a comparator, and a debounce on the search field so typing does not
rebuild every row per keystroke.

### Watcher's Eyes: the ladder's one unique jewel

The second screen asks the same question of a different jewel. A Watcher's Eye is a unique
Prismatic Jewel whose every modifier is conditional on an aura - `+42% to Critical Strike Multiplier
while affected by Hatred`, `10% additional Physical Damage Reduction while affected by
Determination` - so it is a census of what the top builds are standing in, written on one item.

The crawl is the cluster screen's, turned at that jewel: the gems at or above the popularity floor,
the **top twenty builds by DPS of each gem's own ladder page**, one character page each, and the
jewels read out of the item tooltips. Twenty is its own number (`SyncService.WatcherSampleDepth`),
not the cluster sample's twelve: a jewel that maybe a third of the builds run needs more builds in
front of it for the ones that do to be more than a handful.

Reading it costs a hover per item tile, and the reader already does that walk for cluster jewels,
so one page visit answers both screens: **every tile under a tooltip trigger** is hovered, jewels
first, and the pass stops once a jewel has answered. It used to hover the tiles whose alt text
matched `Cluster Jewel`, `Watcher` or `Prismatic Jewel` - a guess about how the site labels an item,
and a guess that missed the eye's tile on a hundred and seven pages in a row while the walk reported
every one of them as read. Nothing asks the site's API for the jewel - it is not in one.

The parser (`Analysis/WatcherEyeParser.cs`) takes the lines a jewel can actually roll, stitches the
ones a narrow tooltip wrapped over two lines, pulls the aura out of the trailing `while affected by
...`, and replaces the roll with `#` so 41% and 38% are one modifier. A rare Prismatic Jewel carries
no aura clause and is not parsed as a Watcher's Eye at all.

**Each tab's log is about that tab.** A character page carries cluster jewels and a jewel socket and
everything else a build is wearing, and one read serves both screens - but the census runs from the
Watcher's Eyes tab and is read there. So the pass asks for what it came for (`eyesOnly`): its lines are
the item tiles, how many eyes came off them, and **each jewel's modifiers as the game printed them**,
with the roll and the aura clause - `eye: Watcher's Eye iLvl 86 · 3 modifiers · +22% to Damage over Time
Multiplier while affected by Malevolence · …`. The cluster narrative - sizes, notables, the
`clusterJewels` key count, the 'Cluster Jewel' label count - belongs to the cluster pass and is printed
there, not here.

**The text arrives escaped, and that was the whole failure.** A string returned by
`EvaluateJavaScriptAsync` is a JSON literal, and on a real machine it came back quoted twice: the
tooltip text carried its line breaks as the two characters `\` and `n`, so every card was one enormous
line, no line of it named an aura, and every eye the census read was dropped as a block with "fewer
than 2 modifiers". The census log said so in six words - `1 lines each` - while the page had answered
perfectly. `Net/JsText.cs` is the one decoder now: the scripts return `b64:` plus a base64 payload
(UTF-8, so Korean character names survive), nothing on the way out can escape anything inside base64,
and `FromResult` still accepts a plain or doubly-quoted string for the calls that return one.

**A tile names its card.** Each item tile carries `data-tooltip-id="r_1i"` and its card is
`#r_1i_tooltip` while the pointer rests on it, so the hover walk asks for the card the tile named
rather than the newest box on screen - which is what made "read one tooltip" mean "read the right one"
at all.

**Where the modifiers actually are.** The character page carries a payload of the character, and that
payload holds `items[]` - every equipped item with its `explicitMods` - beside the `clusterJewels[]`
this app has been reading since the first screen. The cluster read was never privileged: it asked the
payload for clusters and asked a hover card for everything else. `CharacterJsonParser` now reads
Watcher's Eyes out of the same items array, `CharacterPageScraper.Parse` marks such a page
`ItemsFromPayload`, and the reader skips the hover walk entirely for it - a page that carries its
items as data needs no pointer, no tooltip and no timing, and the read is a navigation instead of a
walk. The tooltip path stays as the fallback for a page whose payload is missing.

A block that yields fewer than **two** modifiers is not a jewel at all: the jewel always rolls two or
three, so a block with one or none is a tooltip this read missed. Such a block is dropped and the page
is left unread (`WatcherEyesRead` false, walk version 0), which is why the snapshot can no longer
contain a Watcher's Eye with nothing on it.

A card is read **whole and alone**: the newest popper on screen, all of it. Reading one box of the
card returns the name, the base and the item level and nothing else - which is what eighty jewels
with zero modifiers was - and reading every box on screen returns two items at once.

The aura clause is also what keeps another item out of the ranking. The reader copies **one tooltip
at a time** - the newest box on screen, never the join of everything visible, because two tooltips on
screen are two items - and a line that does not close on an aura is dropped rather than welded onto
the line before it. Without both, a block that held the eye and a rare Prismatic Jewel came back as
one jewel carrying two dozen affixes ("`#% increased Area of Effect +%# Chance to Block Spell Damage
while wielding a Staff %% increased Global Physical Damage ...`"), and those rows ranked as if builds
had rolled them. The same rule is applied when the report is built, so a snapshot written before it
stops showing those rows immediately; `CharacterPageScraper.EyeWalkVersion` is at 7, and the census
re-reads every character the older walk touched.

Two things are deliberately left out of the ranking, and counted anyway, and the first is exactly
three lines: **`x% increased maximum Energy Shield`, `x% increased maximum Life`, `x% increased
maximum Mana`** - the implicits every Watcher's Eye prints whatever it rolls, x between 4 and 6.
They are read, flagged `IsResource`, and printed as a count under the census. They are the only
lines flagged, and only as a whole line: a jewel carries them on top of its two or three rolled
modifiers, so they say nothing about a build, and a phrase list that flagged any mention of life or
mana also flagged *"Regenerate 1.15% of Life per second while affected by Vitality"* - a modifier
builds take the jewel for.

The rolled modifiers are what `MinimumMods` counts. Every eye prints the three implicits, so a block
that yielded the implicits and no rolls is a tooltip this app read badly, not a jewel - the check is
on `RankedCount`, never on the number of lines.

Every share is **of the builds wearing a Watcher's Eye**, not of the builds opened, for the reason
the cluster screen had to unlearn: a build with a rare jewel in that socket could not have rolled
this one. The header prints both numbers (`37 of 96 builds opened wear one`) and the ranking's
caption names the smaller bench, so the two can never be read as one. A jewel whose tooltip gave no
modifier line at all counts as worn and is named separately (`N jewels gave no modifier line`); it is
never a combination, because every one of them would key to the same empty set.

**Two panes: what the jewels carry, and who carries them.** The tab's first pane is the census it
shipped with - the modifier sets as cards, the inspector beside them. The second is the same sample
read the other way round: a rail of every gem the census walked, in coverage order, and the picked
gem's characters under it, most DPS first, each row saying which auras its jewel is conditional on.
Hovering a character prints the jewel itself - name, item level, its rolled-modifier count and every
modifier line as the tooltip wrote it. That is the question a set-of-modifiers card cannot answer
(*which* build runs this, and what exactly is on it), and it is answered from the snapshot, not from
another crawl: both panes are views of the same census, and the button that fills them lives in the
inspector. The rail is the coverage list - a gem nobody read has nothing to list and is not offered -
and stepping it wraps, so the last gem's `›` goes to the first. A character whose page has not been
read says `not read yet` and never `no eye`: an empty list and a page nobody opened are the same
list and different facts.

**Twenty builds a gem, or the pass says why it is short.** The depth is the sample depth from the
settings with a floor of twenty, and the read waits for the gem's table to *hold* that many rows
before it reads it: a ladder page grows its table after the navigation lands, so "the table exists" is
two rows, and a read that stopped there was a census of two. `ReadAsync` takes `minRows` and polls until
the table has them — and a table that is *short* has to sit still for three seconds before the read
believes it: the site fills its ladder in bursts, so a gap between two of them looked exactly like the
end of the data, and coverage rows came back reading `8/8` and `9/9` beside gems that had twenty builds
to offer. A read that does end short now says so in the log — `table: 13 rows and still at 13 after
3.6s, 21 asked for - reading it short` — so a short denominator is a row count somebody can check
rather than a mystery. The gems themselves are the ones at the popularity floor the
settings name *now*, not whoever was above it when the snapshot was cut.

**The sample is the gem's list, not the page's leftovers.** A pass used to take the gem's page
ranked by DPS and then drop every character the snapshot already held — across every gem and every
earlier pass — so a gem whose top twenty had been read once opened builds ranked twenty-nine to
forty-eight on the next run. Ethereal Knives of the Massacre's own ladder named 173M, 162M, 155M down
to 56M, and the sample opened 43M, 42M, 41M. The builds were real and the ranking was not: nothing on
the screen said which tranche of a page a pass had reached, so the sample of a gem drifted away from
its best builds while every label still called them its top builds. `MergeTargets` now opens the
gem's own tracking list first — the exact list the ladder screen prints — and only *tops it up* from
the page when that list is shorter than the depth asked for; it never grows past that depth either.
A build two gems both name is opened once per run and counted by both. And because the page is read
again on the sampling pass, a read that lands while the site is still sorting its table comes back in
the site's default order — a hundred builds whose best DPS sits *below* the gem's own twentieth.
That is not a ranking at all: the page is compared against the tracked list first, and when it
disagrees to that degree it is not used to extend the sample, nor to pick the eye census's twenty
(`sampling {gem}: its page came back in a different order …`).

**A census that did not census says so.** The pass asks each gem's own ladder page for its top twenty.
When that page gives neither a row nor a link - it did not render, or the site answered with a shell -
the gem is left unread instead of being sampled from the builds a previous sync happened to hold. Those
are not the gem's top twenty, and sampling around a failed read is how this screen came to print *"30
builds were opened and none of them wears one"*: thirty builds out of three hundred and sixty, chosen
by nothing. The panel now carries the pass's own accounting (`asked 360 pages over 18 gems - 30 read,
12 gems whose ladder page never rendered`) and the empty state says the census did not finish rather
than claiming the sample wears none.

It is a **button**, not part of SYNC. The census is a second crawl over pages a sync has already
opened - twelve builds a gem for clusters, twenty here - and a sync that silently doubled its own
cost would make the button that starts it the last one anybody presses. `CHARACTERS` are cached by
walk: a page whose tooltips were harvested by **the walk this build reads with**
(`CharacterSnapshot.EyeWalkVersion`) is not opened again, and every page read by an older walk looks
unread, because an empty eye list from a selector that missed the tile is not an answer.

A character page is read as a character page. The reader used to run the builds-page sequence on
it - wait up to fifteen seconds for a table the page does not have, switch and walk a passives rail
that is not there - and that is where the better part of an hour went for a hundred pages. The two
are now separate: a character page waits for its first item tile and hovers it, and the log prints
the elapsed milliseconds of every page.

### The unique cluster jewels

Voices and Megalomaniac are cluster jewels too, but they are not combinations anyone can roll: one
is three jewel sockets, the other is three notables on a fixed base. They would otherwise sit at
the top of a popularity ranking and hide the bases people actually craft, so both lists carry a
**UNIQUES** toggle, and the choice is saved in the settings file (`showUniqueJewels`, on by
default). Hiding them also hides them from the size pill counts, from the Meta combination list
and from the global leader card — a hidden jewel cannot be the headline. The bundled demo carries
55 of them (21 Voices, 34 Megalomaniac) so the toggle is visible without live data.

### Crafting options

Because the weights are known, the app can say what a jewel costs to craft. Picking a
combination — in the Cluster Lab or on the Meta screen — prices it in the "Crafting" card:
the three cheapest routes, each with the expected number of tries and the currency that goes
into them. Both screens show the card and share the selection, so the priced row is outlined
wherever you picked it.

| Route | Assumption | Currency per attempt |
| --- | --- | --- |
| Alt + Aug | magic jewel: one prefix + one suffix | 1 Alt + ½ Aug |
| Chaos Orb | rare jewel: two prefixes + two suffixes (three of a type when the jewel needs it) | 1 Chaos |
| Harvest Reforge | same pool odds as a chaos roll | 1 reforge |
| Fossil (3-socket) | odds treat the fossils as neutral | 1 resonator + 3 fossils |
| Alt → Regal | the magic jewel chases one target of each type, the regal must add the last one | alts + ½ alts of Aug + 1 Regal + 1 Scour + 1 Transmute per cycle |

A jewel can only roll a notable once its item level reaches the notable's level, so the card
names the **minimum iLvl** for the combination (the highest level among its notables) and prices
every route on a base at exactly that level. That is both the cheapest base and the smallest
pool: an iLvl 68 base cannot roll the notables that need 75, so the same combination is easier to
hit than on the iLvl 86 one already in the build. The item card weighs its notables at the
actual item's own level instead, and says so ("at iLvl 86").

A route's chance is the joint probability of every notable landing in the slots the item
actually has: a magic jewel holds one prefix and one suffix, a rare one up to three of each. That
distinction matters most for Alt → Regal, which cannot put two notables of the same type on a
magic jewel - the magic stage lands one, and the regal has to land the other, or the cycle scours
back and starts again. What a cycle costs is therefore a burst of alts, a 45% share of augments,
one regal, one scouring and one transmutation, and the card reports **cycles** for that route
while `1 in N tries` is kept for the routes that reroll a whole item. Costs are counts times the
price of one attempt; prices live in `preview/assets/currency_costs.json` for the preview and
`Theming/CurrencyPrices.cs` for the app. **They are hand-maintained placeholders, not live
prices** - edit them for your league. The defaults follow the league craftofexile.com priced its
methods in (alteration 0.18 c, augmentation, regal, transmutation and scouring 1 c each), because
augment-heavy routes only look expensive next to realistic prices.

Because the level sets the pool, the card gives two figures: the **minimum iLvl** base (cheapest
legal base, smallest pool) and the same craft on an **iLvl 86** base, which is the base most
crafters buy and the level other calculators use. For Cooked Alive + Wasting Affliction on a
medium Fire Damage over Time base:

| | iLvl 68 base (card headline) | iLvl 86 base | craftofexile.com |
| --- | --- | --- | --- |
| per-slot chance | 1.21% | 1.04% | 0.978% |
| Alt → Regal cycles | 159 | 198 | 204 |
| Orbs of Alteration | 6,586 | 9,536 | 10,239 |
| Orbs of Augmentation | 2,964 | 4,291 | 4,179 |
| total chaos | 4.6K c | 6.6K c | 6,635 c |

Two honest limits: fossils are priced but not weighted (the game's fossil table is not in the
bundled data, so fossil rows assume the fossils neither boost nor block anything), and a rare
roll is modelled as two prefixes + two suffixes, widening to three when a combination needs
three of a type, rather than the full affix distribution.

Those tokens live in one place per surface: `preview/designs/designs.css` (plus the generated green
in `preview/atrium.css`) for the browser preview, and `src/ForeverExiled.App/Theming/ThemeCatalog.cs`
for the app. The type is the study's own Inter, bundled with the app in three weights (above).

#### Artwork

Icons are inline SVG (no icon font, no network). The logo is generated for this project.
Everything else is real Path of Exile art, so the cluster jewels and class portraits look
exactly like the game's own inventory icons:

* skill gem icons (`preview/assets/gems/`, `Resources/Images/gem_*.png`) come from
  [PoE-Gems](https://github.com/MuffinsBeGreat/PoE-Gems) — 507 gems, shipped at two sizes;
* cluster jewel icons (`preview/assets/cluster_*.png`, `Resources/Images/cluster_*.png`) come
  from [ExileCraft](https://github.com/jmduea/ExileCraft) (MIT);
* unique cluster jewel icons (`preview/assets/unique_*.png`, `Resources/Images/unique_*.png`) —
  Voices and Megalomaniac, the two unique cluster jewels the ladder samples, from the game's own
  inventory icons as mirrored by [poe-vault](https://poe-vault.com) and lifted onto the 88px canvas
  the cluster bases use. They are the jewels' icons, not the cluster base art: the panel's chips show
  them beside the name, at 15px in both surfaces;
* ascendancy and class portraits (`preview/assets/asc/`, `Resources/Images/asc_*.png`) — 29 plates,
  every one of them the game's own art, none drawn or generated for this project. Twenty-seven come
  from [Path of Building](https://github.com/PathOfBuildingCommunity/PathOfBuilding) (GPL-3.0), whose
  `ascendants` folder stops at Warden. The two that arrived after it — Reliquarian (3.28) and Luminary
  (3.29) — come from the game's own 2D art (`Art/2DArt/UIImages/Common/IconStrDexInt_Reliquarian` and
  `_Luminary`) as mirrored by [pobarchives](https://pobarchives.com)' cache of it: each was cropped
  square around the face and scaled to the chip's 128px (the app) and 141px (the preview), which is
  four to five times the 23-26px the chips draw them at. They are those ascendancies' faces, not the
  Scion's and not a stand-in — the Ascendant's plate is a different picture.

The art itself belongs to Grinding Gear Games and is used here the way poe.ninja uses it, as
identification for a free, non-commercial fan tool. Replace or drop it if that is a problem for
your use.

---

## How the data pipeline works

poe.ninja has no public builds API; the app talks to the same internal endpoints the site
itself uses. Everything below was verified against live responses and against independent
open-source clients (see [`docs/poe-ninja-api.md`](docs/poe-ninja-api.md)).

```
GET /poe1/api/data/index-state                    JSON   leagues + rotating snapshot versions
GET /poe1/api/builds/{version}/search             protobuf  ladder rows + popularity aggregates
GET /poe1/api/builds/dictionary/{hash}            NDIC   string tables for categorical columns
GET /poe1/api/builds/{version}/character          JSON   one character sheet (items, jewels)
```

**Phase 1 — ladder.**
Every search is sent with `sort=dps`, the ordering the site's own builds page uses; without
it the server answers in no particular order and a 100-row page can contain none of the
league's top-DPS builds. The `skills` bucket that comes back gives every main skill's share of
the ladder — the same percentages the site prints in its own "main skills" panel.

Full grading (the default: Settings → **skill grading → FULL**, `--grade-all` in the capture
tool) then reads every skill's own builds page — `?skills=<name>&sort=dps`, the table the site
shows — with the search API as the fallback when a page cannot be read. One request per tracked
skill, paced, and the DPS figures are the site's own column rather than a decode of it. That
matters: the protobuf route answered per-skill searches with a DPS column that only carried the
first row's value, so every other build looked like it had no damage.

Quick grading (Settings → **skill grading → QUICK**) skips those and groups the single
unfiltered page of rows by skill — and escalates to per-skill grading by itself as soon as that
one page fails to cover a quarter of the tracked skills, because it never covers more than a
handful. Faster, but twenty skills then share one page of builds, so
a skill's top row is whatever happened to land on it: fine as a rough ordering, not
comparable to the site's DPS figures. The sync escalates to full grading by itself when the
unfiltered response carries no rows at all.

The main-skill rail is ordered by **peak DPS** — the strongest build of that skill — and shows
that same number, because it is the figure the site's DPS column and its "DPS" sort are about.
The average is a mean over that skill's ladder page and lives in the skill hero and the
cluster cards.

**Phase 2 — cluster jewels (polite: rate-limited, cached).**
For a skill, the top-N builds by DPS get one `/character` request each. The ordering is
poe.ninja's DPS column per ladder row (`dps_total` in the current payload, and the site sorts
on it too), highest first. If no column carries that
name, the parser falls back to the column whose values look like damage (largest numbers,
excluding level / experience / life and friends) and logs which one it picked; if nothing
looks like damage at all, the snapshot is flagged and the UI stops calling the sample
"top-DPS". The rows we ever see
are capped: one `search` call returns at most ~100 rows for the site's current sort, so a
skill's sample is its DPS leaders, not a random or complete slice of the ladder. The sample
size is `SampleDepth` (default 12, Settings → sample depth). Cluster jewels are
extracted from `clusterJewels[]`, `jewels[].itemData` and `items[]` (all three shapes have
existed) and reduced to: size, passive count, enchant type line, notables, small-passive
grants and the `35% increased Effect` fracture.

**Combination identity** is `size + alphabetically sorted notables`, so
`Eye to Eye + Repeater` and `Repeater + Eye to Eye` are the same combination, and a build
running the same jewel twice counts once. Popularity is *builds running it ÷ builds
sampled for that skill*.

### When the ladder comes back without rows

A sync can return the skills and their popularity but no ladder rows: poe.ninja answers
the same `search` call with the aggregate buckets alone. That is the shape of the response
in which nothing can be sampled, so the app now

- retries the call once with the league slug as `overview` (the site's own pages use it)
  before concluding the ladder is empty;
- keeps the rows it did get, even without DPS values, and samples them anyway — the
  character sheet carries the DPS number;
- records a `ladderWarning` on the snapshot, which the app shows in the status bar and the
  preview shows as a banner, instead of an empty lab that looks like a league with no
  cluster jewels.

To see what poe.ninja actually sent, run the capture tool in diagnostic mode:

```powershell
dotnet run --project tools/ForeverExiled.Capture -- --diagnose
```

It prints the total, the dimensions and every column it decoded for both `overview`
values, and writes `diagnostics/search-*.bin` (the raw protobuf) plus a `.txt` summary.
Those two files are what a parser fix needs.

### Scraping the pages before the API

poe.ninja rate-limits its JSON endpoints, and the character endpoint hardest: a crawl of a few
hundred characters earns multi-minute penalties. The same character is also published as a
server-rendered HTML page - the site's own builds table links every row to
`/poe1/builds/{league}/character/{account}/{name}` - which is cached and served far more freely.

So a character is read from **its page first**: the scraper pulls the JSON the page embeds
(Astro island props, or a `application/json` script block), unwraps Astro's `[tag, value]`
encoding, and hands the result to the same parser the JSON endpoint feeds. The jewel sections
are the same data. If a page carries no item data - the one case where the site renders names
only - the log says so and the JSON endpoint is asked instead, so the fallback is automatic
rather than a setting to get right. `--no-pages` (capture tool) and
`AppSettings.PreferCharacterPages` force the endpoint.

A page the parser cannot read is never silently empty: the log reports its size and how many rows
were recognised, and the HTML is saved to `diagnostics/builds-<skill>-<time>.html` so the markup
can be inspected rather than guessed at.

The **builds table is not scraped**: `/poe1/builds/{league}?skills={skill}&sort=dps` arrives as
a 46 KB client-rendered shell with no rows in the HTML (measured), so the ladder comes from the
search API, whose per-skill responses name their DPS column after the skill -
`dps-Righteous Fire.total`. That column, not `dps.total`, is what a filtered table is sorted and
displayed on, and the parser matches it by name before falling back to magnitude guessing. The
page scraper survives only as a last resort for a skill the API leaves empty (and reports what
it found when that happens).

### Rate limiting is deliberate

poe.ninja throttles the character endpoint hard and the `Retry-After` penalty escalates
(observed 81s → 168s → 865s → 3294s). The app therefore:

- serialises every request through a pacer (default one request every 5 s, configurable) and
  never crawls faster than the pace you set — relaxing only closes in on it;
- honours `Retry-After` with a visible countdown on the busy panel, and widens the steady pace
  by 1.5× after each 429;
- sits out a stated pause of up to 10 minutes (the penalties are stated in minutes, so a crawl
  has to be able to absorb one) and stops cleanly beyond that: what was sampled is already
  saved, and the status line says when to press ANALYZE again. A pause is reported as a
  status, not as a failure — the ladder and the characters you already have stay usable;
- saves after every few characters so a long crawl can be cancelled and resumed, and skips
  characters it has already sampled, so each run continues where the last one stopped.

Ladder and dictionary calls use a separate, faster gate (~1.2 s) because they are served from an
aggregate cache, and a dictionary is fetched once per hash per session - every per-skill response
references the same handful — a full sync is ~30–40 s. Only per-character calls use the configurable pacing,
so sampling one skill at depth 12 takes about a minute.

---

## Solution layout

```
ForeverExiled.sln
├─ src/ForeverExiled.Core            net10.0 (no UI dependencies — unit-testable)
│  ├─ Models/                        SkillStat, ClusterJewel, ClusterCombo, MetaAnalysis…
│  ├─ Net/PoeNinjaClient.cs          endpoints, retry/429 handling, pacer
│  ├─ Net/ProtoWire.cs               minimal protobuf wire reader (no codegen)
│  ├─ Net/SearchResponseParser.cs    ladder columns + aggregate dimensions
│  ├─ Net/DictionaryDecoder.cs       NDIC container + legacy protobuf fallback
│  ├─ Net/CharacterJsonParser.cs     character sheet → CharacterSnapshot
│  ├─ Analysis/ClusterJewelParser.cs mod text → structured cluster jewel
│  ├─ Analysis/MetaAnalyzer.cs       per-skill + global aggregation
│  ├─ Analysis/SyncService.cs        two-phase sync, resumable sampling
│  ├─ Analysis/SnapshotStore.cs      JSON cache, settings, diagnostics
│  └─ Resources/demo-snapshot.json   bundled offline sample (embedded resource)
├─ src/ForeverExiled.App             net10.0-windows10.0.19041.0 (MAUI / WinUI 3)
│  ├─ ViewModels/MainViewModel.*.cs  one screen VM, split by screen
│  ├─ Views/                         MainPage shell + ClusterView / PanelView / SettingsView
│  ├─ Themes/                        Colours + styles (dark, gold-accented)
│  └─ Converters, Theming/Palette.cs
├─ tests/ForeverExiled.Core.Tests    xunit: wire format, dictionaries, jewels, aggregation
└─ preview/                          browser mirror of the UI (design aid, not shipped)
```

The MAUI layer is pure MVVM: `MainViewModel` (CommunityToolkit.Mvvm source generators)
owns the state, exposes display item view models (`SkillCardItem`, `ComboItem`, …) and
issues commands; the views contain no logic beyond bindings.

---

### Media assets

`python3 tools/sync_notable_text.py` compiles the notable descriptions in
`preview/assets/notables.json` into `Theming/NotableText.g.cs`; the JSON itself is extracted
from a Path of Building tree file by `tools/build_notable_text.py`.

`python3 tools/build_notable_weights.py ModJewelCluster.lua ClusterJewels.lua` extracts every
cluster notable's spawn weight per cluster base tag into `preview/assets/notable_weights.json`
(300 notables, 54 bases, pool totals around 6,000 each), and `tools/sync_notable_weights.py`
compiles that into `Theming/NotableWeights.g.cs`. Both Lua files come from the Path of Building
repository (`src/Data/`), which is generated from the game's own mod data.

`python3 tools/sync_tag_colors.py` mirrors the hand-picked tag palette in
`preview/assets/tag_colors.json` into `Theming/TagColors.g.cs` (one hue per tag, plus the 12%
tint and 30% edge the chips are drawn with). Edit the JSON, re-run the script, and both the
browser and the app repaint together.

`python3 tools/sync_gem_art.py` rebuilds everything derived from the gem art: the preview's
`assets/gems/index.json` (so the browser knows which gems have art before asking for a 404),
the 64px copies in `Resources/Images/gem_*.png`, and the generated `Theming/GemArt.g.cs`
lookup. Both sides resolve a skill name the same way — exact slug first, then a variant
("Raise Spectre" → "Raise Spectre of Transience"), then a neutral gem glyph.

## Verification without Windows

The app needs Windows, but the risky part — the binary protocol — does not. Two scripts
in `tools/` keep the parsers honest:

```bash
python3 tools/verify_parsers.py   # executable spec: builds real wire-format payloads
                                  # (protobuf search response, NDIC dictionary, character
                                  # JSON) and asserts decoding, DPS parsing, jewel parsing
                                  # and aggregation match the C# logic
python3 tools/check_csharp.py     # parses every .cs file with tree-sitter's C# grammar, and does
                                  # the two compiler passes the grammar cannot: missing usings
                                  # (CS0246) and constructor calls that no longer match their
                                  # signature (CS1503/CS1729)
python3 tools/check_xaml.py       # validates XAML: resource keys, binding paths, command
                                  # names and image references against the C#
python3 tools/check_themes.py     # the eleven palettes: completeness, contrast, no frozen
                                  # colours, and that switching them is actually wired up
                                  # — in the MAUI app and in the browser preview
python3 tools/check_shares.py     # that every percentage is of the builds that run a jewel of
                                  # that size, that a bar is drawn at the figure beside it, and
                                  # that both surfaces print the bench they divide by
node tools/preview_smoke_test.js  # drives the preview in jsdom: screens, filters, the picker
python3 tools/generate_demo_snapshot.py   # regenerates the bundled sample snapshot
```

`verify_parsers.py` caught two real bugs during development (cluster jewels wrapped in
`itemData` inside `clusterJewels[]`, and DPS values written with thousands separators), and
`check_xaml.py` caught a missing binding target and a stale command name.

---

## Known limitations

- **The builds API is undocumented and versioned per snapshot.** The snapshot hash comes
  from `index-state` on every sync, so it self-heals across seasons, but poe.ninja can
  still change the payload shape. When a decode fails the raw payload is written to
  `…/forever-exiled/diagnostics/` and the status bar reports it instead of silently
  showing zero builds.
- **Watcher's Eye data is read from tooltips.** The jewel has no JSON anywhere in the app's reach:
  its modifiers exist in a hover card the browser reader copies out of the page. A tooltip that does
  not open, or a build whose jewels are not drawn, is a build counted as "opened, no eye" rather than
  as an eye with no modifiers - and the census logs both numbers, names the tiles it hovered, and
  keeps the first few pages that mention the jewel without handing it over.
- **A page is a page's work.** Character pages and builds pages are read by different sequences; a
  character page that is asked for while it is already loaded is read where it stands instead of
  waiting out a navigation that will not fire.
- **The hidden browser is made, not assumed.** WebView2 creates its `CoreWebView2` asynchronously, so
  every read waits up to ten seconds for it and asks for it if nobody has. Without that, the first
  script of the session ran before the browser existed and the census died on
  `ExecuteScriptAsync(): Failed because a valid CoreWebView2 is not present` - a browser that was not
  there yet, reported as a census that failed.
- **Cluster data is a sample, not a census.** Counting every character in a league would
  mean tens of thousands of rate-limited requests. Sample depth is configurable (6–30
  builds per skill) and every percentage is shown against the sample size.
- **DPS is poe.ninja's weighted meta DPS**, not Path of Building's full calculation.
- Windows only, by design (MAUI/WinUI 3 desktop).
- The bundled sample data is synthetic-but-realistic and always labelled `SAMPLE DATA`.

## Roadmap

- Timemachine comparison (week-over-week shifts in cluster popularity).
- Keep-percentile filters ("only builds above 50M DPS") before aggregation.
- Pin/favourite combinations and diff two leagues side by side.
