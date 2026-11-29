#!/usr/bin/env python3
"""Every ascendancy the app can print must have a face, in both places.

The chips under a skill's title show a class portrait. The lists of names live in two files —
`Theming/Palette.cs` for the app and `preview/model.js` for the 8080 preview — and the art lives in
two folders, `Resources/Images/asc_<name>.png` (128x128, the app) and `preview/assets/asc/<name>.jpg`
(152x152, the preview). A league can hand back an ascendancy newer than the build: Reliquarian (3.28)
and Luminary (3.29) are Scion's, and their chips showed a name with no portrait at all because
neither folder had the file. The game paints those two with the Scion's portrait rather than a plate
of their own, so they resolve through the fallback table rather than through art of their own — no
picture is invented for them. This fails when the two lists disagree, when a listed name has no art,
when the art has the wrong size, when a fallback names a class with no art, or when art sits in the
folder without a name to claim it.

    python3 tools/check_ascendancy_art.py
"""

from __future__ import annotations

import re
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PALETTE = ROOT / "src" / "ForeverExiled.App" / "Theming" / "Palette.cs"
MODEL = ROOT / "preview" / "model.js"
APP_ART = ROOT / "src" / "ForeverExiled.App" / "Resources" / "Images"
WEB_ART = ROOT / "preview" / "assets" / "asc"

APP_SIZE = (128, 128)
# the app cuts a 21-26px circle out of a 128 square, so that one is fixed; the preview's plates go
# through object-fit: cover and range from 127x127 to 152x152, so only "big enough and roughly
# square" can be enforced there
WEB_MIN = 100
WEB_ASPECT = 1.4

failures: list[str] = []


def fail(message: str) -> None:
    failures.append(message)


def png_size(path: Path) -> tuple[int, int] | None:
    head = path.read_bytes()[:24]
    if head[:8] != b"\x89PNG\r\n\x1a\n" or head[12:16] != b"IHDR":
        return None
    width, height = struct.unpack(">II", head[16:24])
    return width, height


def jpeg_size(path: Path) -> tuple[int, int] | None:
    data = path.read_bytes()
    index = 2
    while index < len(data) - 9:
        if data[index] != 0xFF:
            index += 1
            continue
        marker = data[index + 1]
        if marker in (0xC0, 0xC1, 0xC2, 0xC3, 0xC5, 0xC6, 0xC7, 0xC9, 0xCA, 0xCB, 0xCD, 0xCE, 0xCF):
            height, width = struct.unpack(">HH", data[index + 5:index + 9])
            return width, height
        if marker in (0xD8, 0xD9) or 0xD0 <= marker <= 0xD7:
            index += 2
            continue
        length = struct.unpack(">H", data[index + 2:index + 4])[0]
        index += 2 + length
    return None


def app_names() -> set[str]:
    text = PALETTE.read_text(encoding="utf-8")
    block = re.search(r"AscendancyArt = new\(StringComparer\.OrdinalIgnoreCase\)\s*\{(.*?)\};", text, re.S)
    if not block:
        fail("Palette.cs: no AscendancyArt set — the chips cannot resolve a portrait")
        return set()
    return set(re.findall(r'"([^"]+)"', block.group(1)))


def app_base_classes() -> dict[str, str]:
    text = PALETTE.read_text(encoding="utf-8")
    block = re.search(r"BaseClasses = new\(StringComparer\.OrdinalIgnoreCase\)\s*\{(.*?)\};", text, re.S)
    if not block:
        fail("Palette.cs: no BaseClasses map — an ascendancy newer than the art shows no portrait")
        return {}
    pairs = re.findall(r'\["([^"]+)"\]\s*=\s*"([^"]+)"', block.group(1))
    return {name.lower(): base.lower() for name, base in pairs}


def web_names() -> set[str]:
    text = MODEL.read_text(encoding="utf-8")
    block = re.search(r"const ASC_ART = \{(.*?)\};", text, re.S)
    if not block:
        fail("preview/model.js: no ASC_ART map — the preview cannot resolve a portrait")
        return set()
    return {key.lower() for key in re.findall(r"(\w+):\s*'[^']+'", block.group(1))}


def web_base_classes() -> dict[str, str]:
    text = MODEL.read_text(encoding="utf-8")
    block = re.search(r"const BASE_CLASS = \{(.*?)\};", text, re.S)
    if not block:
        fail("preview/model.js: no BASE_CLASS map — it cannot fall back for a new ascendancy")
        return {}
    pairs = re.findall(r"(\w+):\s*'([^']+)'", block.group(1))
    return {name.lower(): base.lower() for name, base in pairs}


def main() -> int:
    names = app_names()
    bases = app_base_classes()
    web = web_names()
    web_bases = web_base_classes()

    for name in sorted(names):
        key = name.lower()
        app_file = APP_ART / f"asc_{key}.png"
        web_file = WEB_ART / f"{key}.jpg"

        if not app_file.exists():
            fail(f"{app_file.relative_to(ROOT)}: missing — Palette.cs lists {name} but the app has no portrait")
        else:
            size = png_size(app_file)
            if size != APP_SIZE:
                fail(f"{app_file.relative_to(ROOT)}: {size} — the class chip is cut from {APP_SIZE[0]}px")

        if not web_file.exists():
            fail(f"{web_file.relative_to(ROOT)}: missing — the preview draws {name} but has no portrait")
        else:
            size = jpeg_size(web_file)
            if size is None:
                fail(f"{web_file.relative_to(ROOT)}: not a JPEG the browser can size")
            else:
                width, height = size
                if min(width, height) < WEB_MIN or max(width, height) / min(width, height) > WEB_ASPECT:
                    fail(f"{web_file.relative_to(ROOT)}: {width}x{height} — the plates are square-ish "
                         f"and at least {WEB_MIN}px, because the chip crops to a circle")

    for name in sorted(web - {n.lower() for n in names}):
        fail(f"preview/model.js draws {name} but Palette.cs does not list it — the two would disagree")

    for name in sorted({n.lower() for n in names} - web):
        fail(f"Palette.cs lists {name} but preview/model.js does not draw it")

    # the fallback tables have to agree, or a new ascendancy shows a face in one app and a hole in the other
    for name in sorted(set(bases) | set(web_bases)):
        if bases.get(name) != web_bases.get(name):
            fail(f"{name}: Palette.BaseClasses says {bases.get(name)!r}, preview BASE_CLASS says "
                 f"{web_bases.get(name)!r}")

    # Every ascendancy in the map must resolve to real art: either its own plate or its class's.
    # Reliquarian and Luminary take the second road on purpose — the game paints them with the
    # Scion's portrait, so there is no plate of their own to invent.
    lower = {n.lower() for n in names}
    for name, base in sorted(bases.items()):
        if base not in lower:
            fail(f"{base}: {name} falls back to this class, but it has no portrait art")
        if name not in lower and base not in lower:
            fail(f"{name}: neither the ascendancy nor the class it falls back to has art")

    # art nobody claims is a portrait that was dropped in and forgotten — usually a stand-in that
    # should have come back out, so say so instead of letting it sit there unused
    claimed = lower
    for path in sorted(APP_ART.glob("asc_*.png")):
        if path.stem[4:].lower() not in claimed:
            fail(f"{path.relative_to(ROOT)}: no ascendancy or class claims this portrait")
    for path in sorted(WEB_ART.glob("*.jpg")):
        if path.stem.lower() not in claimed:
            fail(f"{path.relative_to(ROOT)}: no ascendancy or class claims this portrait")

    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print(f"ascendancy art: {len(names)} names, {len(bases)} ascendancies mapped to a class, "
          f"app and preview in sync")
    return 0


if __name__ == "__main__":
    sys.exit(main())
