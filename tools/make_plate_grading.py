#!/usr/bin/env python3
"""Bake the study's plate grading into the app's copies of the six plates.

The study screenshots its plates through a CSS filter chain:

    filter: grayscale(.86) saturate(.9) contrast(1.04) brightness(.95);

MAUI has no filter on an Image, so the same chain is applied once, here, to the app's
copies in Resources/Images. The originals in preview/assets/splash stay untouched: they
are the supplied art, and this is only what the frame does to it, in the frame's order.

Re-run after replacing any splash image.
"""
from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageEnhance, ImageOps

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "preview" / "assets" / "splash"
TARGET = ROOT / "src" / "ForeverExiled.App" / "Resources" / "Images"

# the app's plate name -> the splash art it is a copy of
PLATES = {
    "plate_clusters.jpg": "bleed_grove.jpg",
    "plate_watchers.jpg": "tab_watchers_eye.jpg",
    "plate_rare.jpg": "tab_rare_items.jpg",
    "plate_flasks.jpg": "tab_flasks.jpg",
    "plate_economy.jpg": "tab_economy.jpg",
    "plate_settings.jpg": "tab_settings.jpg",
}

GRAYSCALE = 0.86
SATURATE = 0.9
CONTRAST = 1.04
BRIGHTNESS = 0.95


def grade(image: Image.Image) -> Image.Image:
    """grayscale(g) in CSS is a blend toward luminance, not a switch to grey."""
    grey = ImageOps.grayscale(image).convert("RGB")
    image = Image.blend(image, grey, GRAYSCALE)
    image = ImageEnhance.Color(image).enhance(SATURATE)
    image = ImageEnhance.Contrast(image).enhance(CONTRAST)
    return ImageEnhance.Brightness(image).enhance(BRIGHTNESS)


def main() -> int:
    for plate, art in PLATES.items():
        source = SOURCE / art
        if not source.exists():
            raise SystemExit(f"missing source art: {source}")

        with Image.open(source) as opened:
            graded = grade(opened.convert("RGB"))

        target = TARGET / plate
        graded.save(target, "JPEG", quality=88, optimize=True, progressive=True)
        print(f"{plate:24} <- {art:26} {graded.width}x{graded.height}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
