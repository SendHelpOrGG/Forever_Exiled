#!/usr/bin/env python3
"""Every unique cluster jewel the app can name must carry its own icon, in both apps.

Voices is a large cluster jewel with three sockets and Megalomaniac a medium one with three
notables; the game gives each a picture of its own, and a chip that showed only the name (or the
cluster base art) made a unique read like a rolled jewel. The table lives twice — `Palette.UniqueArt`
for the app and `UNIQUE_ART` in `preview/model.js` for the 8080 preview — and the files live twice,
`Resources/Images/unique_<slug>.png` and `preview/assets/unique_<slug>.png`. This fails when the two
tables disagree, when a name has no file on either side, when an icon is too small or not square
enough to be the item art, when the panel's chip stops binding the icon at all, or when the row stops
following the size selector (it was pinned to medium once, and said "none sampled" on Large where the
app listed the large jewel) or loses the empty state the two surfaces now share.

    python3 tools/check_unique_art.py
"""

from __future__ import annotations

import re
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PALETTE = ROOT / "src" / "ForeverExiled.App" / "Theming" / "Palette.cs"
ITEMS = ROOT / "src" / "ForeverExiled.App" / "ViewModels" / "DisplayItems.cs"
JEWEL_CARD = ROOT / "src" / "ForeverExiled.App" / "ViewModels" / "JewelCard.cs"
CLUSTERS = ROOT / "src" / "ForeverExiled.App" / "ViewModels" / "MainViewModel.Clusters.cs"
PANEL = ROOT / "src" / "ForeverExiled.App" / "Views" / "PanelView.xaml"
MODEL = ROOT / "preview" / "model.js"
PREVIEW = ROOT / "preview" / "atrium.js"
STUDY = ROOT / "preview" / "designs" / "designs.js"
APP_ART = ROOT / "src" / "ForeverExiled.App" / "Resources" / "Images"
WEB_ART = ROOT / "preview" / "assets"

# the game's item icons are 78x78; these are lifted onto the 88px canvas the cluster bases use
MIN_SIDE = 64
MAX_ASPECT = 1.15

failures: list[str] = []


def fail(message: str) -> None:
    failures.append(message)


def png_size(path: Path) -> tuple[int, int] | None:
    head = path.read_bytes()[:24]
    if head[:8] != b"\x89PNG\r\n\x1a\n" or head[12:16] != b"IHDR":
        return None
    return struct.unpack(">II", head[16:24])


def app_table() -> dict[str, str]:
    text = PALETTE.read_text(encoding="utf-8")
    block = re.search(r"UniqueArt = new\(StringComparer\.OrdinalIgnoreCase\)\s*\{(.*?)\};", text, re.S)
    if not block:
        fail("Palette.cs: no UniqueArt table — a unique jewel's chip has no icon to show")
        return {}
    pairs = re.findall(r'\["([^"]+)"\]\s*=\s*"([^"]+)"', block.group(1))
    return {name.lower(): file for name, file in pairs}


def web_table() -> dict[str, str]:
    text = MODEL.read_text(encoding="utf-8")
    block = re.search(r"const UNIQUE_ART = \{(.*?)\};", text, re.S)
    if not block:
        fail("preview/model.js: no UNIQUE_ART map — the preview's unique chips would be text alone")
        return {}
    pairs = re.findall(r"(\w+):\s*'([^']+)'", block.group(1))
    return {name.lower(): path for name, path in pairs}


def main() -> int:
    app = app_table()
    web = web_table()

    for name in sorted(set(app) - set(web)):
        fail(f"{name}: Palette.UniqueArt knows it but preview/model.js does not draw it")
    for name in sorted(set(web) - set(app)):
        fail(f"{name}: preview/model.js draws it but Palette.UniqueArt does not list it")

    for name, file in sorted(app.items()):
        slug = Path(file).stem.removeprefix("unique_")
        if slug != name:
            fail(f"{name}: the app's file is {file}, which does not match the name (unique_{name}.png)")

        app_file = APP_ART / file
        web_file = WEB_ART / f"unique_{slug}.png"
        for path, side in ((app_file, "the app"), (web_file, "the preview")):
            if not path.exists():
                fail(f"{path.relative_to(ROOT)}: missing — {side} has no icon for {name}")
                continue
            size = png_size(path)
            if size is None:
                fail(f"{path.relative_to(ROOT)}: not a PNG")
                continue
            width, height = size
            if min(width, height) < MIN_SIDE:
                fail(f"{path.relative_to(ROOT)}: {width}x{height} — an item icon below {MIN_SIDE}px "
                     f"is a thumbnail, not the art")
            if max(width, height) / min(width, height) > MAX_ASPECT:
                fail(f"{path.relative_to(ROOT)}: {width}x{height} — the item icons are square")

    # the wiring: one rule decides what a jewel looks like, and every surface asks it
    palette = PALETTE.read_text(encoding="utf-8")
    if "public static string ImageForJewel(" not in palette:
        fail("Theming/Palette.cs: ImageForJewel is gone — the surfaces each pick their own art again")

    items = ITEMS.read_text(encoding="utf-8")
    if "Palette.ImageForJewel(" not in items:
        fail("ViewModels/DisplayItems.cs: the combination no longer asks Palette.ImageForJewel for its "
             "art, so a unique card falls back to the cluster base plate")

    jewel_card = JEWEL_CARD.read_text(encoding="utf-8")
    if "Palette.ImageForJewel(" not in jewel_card:
        fail("ViewModels/JewelCard.cs: the item card draws Palette.ImageForClusterSize for a named "
             "unique — that is the Megalomaniac-over-a-medium-plate the reader reported")

    # the property has to live on the class the chip binds: written onto a neighbour it compiles into
    # nothing the panel can see, which is how the first cut of this put it on PillItem by accident
    # the getter may carry a private setter: the card list pools its rows and re-points them, so the
    # properties it publishes are settable inside the class
    property_pattern = re.compile(r"public string IconImage \{ get;(?: private set;)? \}")
    declarations = len(property_pattern.findall(items))
    if declarations != 1:
        fail(f"ViewModels/DisplayItems.cs: {declarations} IconImage declarations — the combination "
             f"item needs exactly one")
    elif property_pattern.search(items).start() < items.find("class ComboItem"):
        fail("ViewModels/DisplayItems.cs: IconImage is declared before ComboItem, so it belongs to "
             "another item class and the unique chip binds nothing")

    panel = PANEL.read_text(encoding="utf-8")
    if 'Source="{Binding IconImage}"' not in panel:
        fail("Views/PanelView.xaml: the unique chip does not bind IconImage — the icons are invisible")

    model = MODEL.read_text(encoding="utf-8")
    if "function jewelIcon(" not in model:
        fail("preview/model.js: jewelIcon() is gone — the tooltip and the cards pick their own art")
    if "jewelIcon(combo.size, name)" not in model:
        fail("preview/model.js: the item tooltip draws the cluster base plate instead of the jewel's "
             "own icon")

    preview = PREVIEW.read_text(encoding="utf-8")
    if "uniqueIcon(name)" not in preview:
        fail("preview/atrium.js: the unique chips no longer ask uniqueIcon() for their icon")
    if preview.count("jewelIcon(combo.size, jewel.itemName)") < 2:
        fail("preview/atrium.js: a combination card or the item card it raises no longer asks "
             "jewelIcon() — one of them is drawing the base plate for a unique")

    # the row is the current size's jewels, the way the app builds it: pinned to medium it said "none
    # sampled" on Large, where the app lists the large jewel — which is what made the preview look old
    row = preview[preview.find("function uniquesHtml("):]
    following = row.find("\nfunction ", 10)
    if following > 0:
        row = row[:following]
    if "state.size" not in row:
        fail("preview/atrium.js: uniquesHtml no longer reads state.size — the row is pinned to one "
             "size, so picking Large shows nothing while the app lists the large jewel")

    # and when there is nothing to list, both surfaces have to say so in the same words
    if "{Binding UniqueEmptyText}" not in panel:
        fail("Views/PanelView.xaml: the unique row has no empty state, so an empty size is a blank "
             "line under the caption")
    if "none at {" not in CLUSTERS.read_text(encoding="utf-8"):
        fail("ViewModels/MainViewModel.Clusters.cs: the unique row's empty state no longer names the "
             "size that is empty")

    study = STUDY.read_text(encoding="utf-8")
    if study.count("jewelArt(c)") < 2:
        fail("preview/designs/designs.js: the study's jewel card or its tooltip is drawing the base "
             "plate, so it no longer shows the rule the app follows")
    if "art.unique(u.art)" not in study:
        fail("preview/designs/designs.js: the study's unique chips lost their icon, so the "
             "measurement no longer matches the app")

    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print(f"unique jewel art: {len(app)} icons ({', '.join(sorted(app))}), app and preview in sync")
    return 0


if __name__ == "__main__":
    sys.exit(main())
