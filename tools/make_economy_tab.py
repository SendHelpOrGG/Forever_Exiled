#!/usr/bin/env python3
"""
Economy tab composite: the three golden faces lifted off their black field and set over the supplied
room photograph.

The faces are the only saturated thing in their frame — the smoke behind them is grey — so the matte is
built on saturation first, brightness second for the white speculars, and warmth third for the gold that
has dropped into shadow: the pieces read far redder than blue, the smoke reads slightly bluer than red,
and that holds all the way down into the dark. The smoke is left behind instead of being carried over as
a grey cloud. Their own dark crevices are gold-tinted, so they survive both tests and the faces
stay solid.

It is a matte, not a cut. Each piece wears a dark rim that is darker and less saturated than the gold it
frames; a threshold lands inside that rim and slices the silhouette, which is exactly how the first
version ended up with the orbs' edges chopped flat. Ramps keep the rim, so the pieces stay round, and
the smoke's faint tint is held back by the same ramp read only near a solid piece.

The background is small: 246×166. It is upscaled hard and left soft on purpose rather than being
sharpened into halo artefacts — at the size the tab shows it, through a mask and at 70 % opacity, it
reads as a dim room behind the faces.

    /path/to/python tools/make_economy_tab.py
"""

from pathlib import Path

from PIL import Image, ImageChops, ImageEnhance, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
TABS = ROOT / 'preview' / 'assets' / 'tabs'
SRC = TABS / 'src'
OUT = TABS / 'economy.jpg'

W, H = 1920, 1080
TARGET_W = 1150
CENTRE = (int(W * 0.52), int(H * 0.40))


def fill_holes(mask):
    """Anything the silhouette encloses is part of it — gold is not uniformly saturated: its speculars
    are near-white and its deepest shadows are dark bronze, and both would otherwise come out as holes
    with the photograph showing through the faces."""
    w, h = mask.size
    q = 4
    small = mask.resize((w // q, h // q), Image.BILINEAR).point(lambda v: 255 if v > 128 else 0)
    sw, sh = small.size
    px = small.load()
    outside = Image.new('L', (sw, sh), 0)
    opx = outside.load()
    stack = [(x, 0) for x in range(sw)] + [(x, sh - 1) for x in range(sw)]
    stack += [(0, y) for y in range(sh)] + [(sw - 1, y) for y in range(sh)]
    while stack:
        sx, sy = stack.pop()
        if sx < 0 or sy < 0 or sx >= sw or sy >= sh or px[sx, sy] == 255 or opx[sx, sy] == 255:
            continue
        opx[sx, sy] = 255
        stack += [(sx + 1, sy), (sx - 1, sy), (sx, sy + 1), (sx, sy - 1)]
    holes = ImageChops.invert(ImageChops.lighter(outside, small))
    holes = holes.filter(ImageFilter.GaussianBlur(1)).resize((w, h), Image.BILINEAR)
    return ImageChops.lighter(mask, holes)


def ramp(lo, hi):
    """A soft 0–255 ramp between two levels, so a matte can be a gradient instead of a cut."""
    def f(v):
        if v <= lo:
            return 0
        if v >= hi:
            return 255
        return int(255 * (v - lo) / (hi - lo))
    return f


def keyed_faces():
    img = Image.open(SRC / 'economy-faces.png').convert('RGB')
    r, g, b = img.split()
    top = ImageChops.lighter(ImageChops.lighter(r, g), b)
    low = ImageChops.darker(ImageChops.darker(r, g), b)
    sat = ImageChops.subtract(top, low)                       # 0 for the grey smoke and the black field
    luma = img.convert('L')

    # Ramps, not thresholds. Every piece carries a dark rim, darker than the polished face and barely
    # more saturated, and a hard cut lands inside that rim — which is how the first version came out
    # with the orbs' edges chopped off. A soft ramp keeps the rim, so the silhouette stays round. Gold
    # is measured on saturation and white speculars on brightness, as before, since a polished face
    # throws highlights that carry almost no colour at all.
    # Gold reflects far more red than blue, and it stays warm in shadow long after it has lost both its
    # brightness and most of its saturation; the smoke behind the pieces is the opposite, a cool grey
    # that reads red-minus-blue at or below zero. That one number is what carries the underside of the
    # pieces — the matte built on saturation and brightness alone cut the middle piece's lower lobe off
    # where the gold drops into shadow, which is the cropped bottom the eye caught.
    warm = ImageChops.subtract(r, b)
    soft = ImageChops.lighter(ImageChops.lighter(sat.point(ramp(10, 36)), luma.point(ramp(58, 100))),
                              warm.point(ramp(2, 14)))
    hard = soft.point(lambda v: 255 if v >= 96 else 0)
    hard = hard.filter(ImageFilter.MinFilter(9)).filter(ImageFilter.MaxFilter(11))   # drop smoke speckles
    hard = fill_holes(hard)

    # the ramp only counts within sight of a solid piece: that keeps the smoke's faint tint, and the
    # specks it leaves in the void, out of the final frame. The extra 7 window is the lip of shadow the
    # pieces throw onto the field — part of the object to the eye, and missing without it.
    mask = ImageChops.lighter(ImageChops.multiply(soft, hard.filter(ImageFilter.MaxFilter(21))),
                              hard.filter(ImageFilter.MaxFilter(7)))
    mask = mask.filter(ImageFilter.GaussianBlur(1.4))

    out = img.convert('RGBA')
    out.putalpha(mask)
    return out.crop(mask.getbbox())


def scene():
    img = Image.open(SRC / 'economy-scene.png').convert('RGB')
    # 246×166 is far from 16:9: match the width, then keep the upper part of the frame so the head sits
    # where it should rather than sliding into the middle band
    k = W / img.width
    img = img.resize((W, int(img.height * k)), Image.LANCZOS)
    top = int((img.height - H) * 0.35) if img.height > H else 0
    img = img.crop((0, top, W, top + H))
    img = img.filter(ImageFilter.GaussianBlur(0.6))
    return ImageEnhance.Brightness(img).enhance(0.9)


def build():
    bg = scene()
    art = keyed_faces()
    k = TARGET_W / art.width
    art = art.resize((TARGET_W, int(art.height * k)), Image.LANCZOS)
    x = CENTRE[0] - art.width // 2
    y = CENTRE[1] - art.height // 2

    # A soft dark pocket first. The pieces fade into their own shadow along the bottom: the art gives the
    # matte almost nothing to hold on to down there, so the edge arrives soft and ragged, and over a lit
    # photograph that soft edge reads as a cut. Given a dark place to fade into, the same edge is just
    # shadow, which is what it is.
    foot = Image.new('L', (W, H), 0)
    foot.paste(art.split()[3], (x, y))
    foot = foot.filter(ImageFilter.GaussianBlur(72)).point(lambda v: 255 - int(v * 0.80))
    bg = ImageChops.multiply(bg, Image.merge('RGB', (foot, foot, foot)))

    glow = Image.new('L', (W, H), 0)
    glow.paste(art.split()[3], (x, y))
    glow = glow.filter(ImageFilter.GaussianBlur(120)).point(lambda v: int(v * 0.40))
    gold = Image.new('RGB', (W, H), (150, 108, 40))
    bg = ImageChops.screen(bg, Image.composite(gold, Image.new('RGB', (W, H), (0, 0, 0)), glow))

    frame = bg.convert('RGBA')
    frame.alpha_composite(art, (x, y))
    return frame.convert('RGB')


def main():
    img = build()
    img.save(OUT, quality=92, optimize=True)
    print(f'{OUT} {img.size} {OUT.stat().st_size // 1024} KB')


if __name__ == '__main__':
    main()
