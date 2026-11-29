#!/usr/bin/env python3
"""Turn the browser preview into a palette-driven copy of the app.

preview/styles.css was written as the app's green, with its colours spelled out: `#3fae7a`,
`rgba(63,174,122,.55)`, a dozen hand-mixed slates. That is why 8080 sat still while the app
learned ten more palettes — the preview had no palette to swap.

This rewrites every chrome and accent literal into a variable named after the colour it replaces
(`#1a242d` → `var(--c-1a242d)`, `rgba(63,174,122,.55)` → `color-mix(in srgb, var(--c-3fae7a) 55%,
transparent)`) and emits preview/palettes.css with one block per palette. Atrium's block is the
frozen originals, so the green preview is pixel-for-pixel what it was; the other ten re-express
each colour in the new palette by keeping its lightness and taking the hue and saturation of the
palette's own field, text, gold or accent — the same way the app derives its surfaces.

Two families are deliberately left alone: white and black overlays (structure, not colour) and
PoE's own language — rarity colours, damage-type colours, the item frame — which means the same
thing in every theme.

    python3 tools/make_preview_palettes.py           # rewrite + emit
    python3 tools/make_preview_palettes.py --report  # print the mapping and change nothing
"""

from __future__ import annotations

import colorsys
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
STYLES = ROOT / "preview" / "styles.css"
PALETTES_CSS = ROOT / "preview" / "palettes.css"
PALETTES_JS = ROOT / "preview" / "palettes.js"
TOKENS = ROOT / "src" / "ForeverExiled.App" / "Theming" / "ThemeTokens.g.cs"

# PoE's own language and the app's semantic colours: identical in every palette, so they keep
# their literal and are never turned into variables.
SEMANTIC = {
    # damage types and cluster sizes
    (0x6C, 0xB8, 0xE8), (0xE8, 0x79, 0x4A), (0xE7, 0xC5, 0x5E), (0xA1, 0x7F, 0xE0),
    (0xB6, 0xBE, 0xC8), (0x74, 0xC6, 0xA2), (0x4A, 0x90, 0xE2), (0xD5, 0x9D, 0x40),
    (0xE0, 0x60, 0x5E),
    # PoE rarity, gems, currency
    (0xFF, 0xFF, 0x77), (0x88, 0x88, 0xFF), (0xAF, 0x60, 0x25), (0x1B, 0xA2, 0x9B),
    (0xAA, 0x9E, 0x82), (0xC8, 0xC8, 0xC8), (0xD2, 0x00, 0x00),
    # the item tooltip and the cluster jewel's frame
    (0xC9, 0xA2, 0x4C), (0x8F, 0x8B, 0x80), (0x6F, 0x7A, 0x86), (0xA2, 0x91, 0x62),
    (0xF0, 0xEA, 0xDD), (0x4B, 0x4A, 0x40), (0x7C, 0x6B, 0x33), (0x4A, 0x3F, 0x1D),
    (0x2A, 0x24, 0x12), (0x6A, 0x5F, 0x3C), (0x08, 0x09, 0x0A), (0x8D, 0x8B, 0x76),
    # failure, and the damage-type tints the preview spells out
    (0x4A, 0x2F, 0x31), (0x63, 0x39, 0x3B), (0xD9, 0x8A, 0x88),
    (0x7E, 0x56, 0xC8), (0x4E, 0x6C, 0xD2), (0x7C, 0xB3, 0xEC), (0xBC, 0xA3, 0xEE),
}

STRUCTURAL = {(255, 255, 255), (0, 0, 0)}

HEX_RE = re.compile(r"#([0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b")
RGB_RE = re.compile(r"rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*([\d.]+)\s*)?\)")
ROOT_RE = re.compile(r":root \{.*?\n\}\n", re.S)


# --------------------------------------------------------------------------- colour helpers

def to_rgb(hex_text: str) -> tuple[tuple[int, int, int], float]:
    value = hex_text.lstrip("#")
    if len(value) == 3:
        value = "".join(c * 2 for c in value)
    alpha = 1.0
    if len(value) == 8:                     # the preview writes #RRGGBBAA? no: #AARRGGBB is XAML.
        alpha = int(value[:2], 16) / 255    # this file only ever uses 6 or 3, kept for safety
        value = value[2:]
    return (int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16)), alpha


def rgb_to_hex(rgb: tuple[float, float, float]) -> str:
    return "#" + "".join(f"{max(0, min(255, round(c))):02x}" for c in rgb)


def hsl(rgb: tuple[int, int, int]) -> tuple[float, float, float]:
    r, g, b = (c / 255 for c in rgb)
    h, l, s = colorsys.rgb_to_hls(r, g, b)
    return h, s, l


def from_hsl(h: float, s: float, l: float) -> tuple[int, int, int]:
    r, g, b = colorsys.hls_to_rgb(h % 1.0, max(0.0, min(1.0, l)), max(0.0, min(1.0, s)))
    return (round(r * 255), round(g * 255), round(b * 255))


def luminance(rgb: tuple[int, int, int]) -> float:
    def channel(v: int) -> float:
        c = v / 255
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    r, g, b = rgb
    return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b)


# ------------------------------------------------------------------------------- the tokens

def read_tokens() -> list[dict[str, str]]:
    text = TOKENS.read_text(encoding="utf-8")
    fields = ["Id", "Label", "Tag", "Bg", "Panel", "Line", "Line2", "Accent", "AccentSoft", "AccentHi",
              "AccentLo", "AccentInk", "Gold", "GoldSoft", "Note", "Mod", "Text", "Muted", "Faint"]
    rows = []
    for match in re.finditer(r"new\((.*?)\),", text, re.S):
        values = re.findall(r'"([^"]*)"', match.group(1))
        if len(values) == len(fields):
            rows.append(dict(zip(fields, values)))
    if not rows:
        raise SystemExit("no palettes found in ThemeTokens.g.cs — run tools/make_theme_tokens.py")
    return rows


def anchors(palette: dict[str, str]) -> dict[str, tuple[int, int, int]]:
    return {
        "bg": to_rgb(palette["Bg"])[0],
        "panel": to_rgb(palette["Panel"])[0],
        "text": to_rgb(palette["Text"])[0],
        "gold": to_rgb(palette["Gold"])[0],
        "accent": to_rgb(palette["Accent"])[0],
    }


# ------------------------------------------------------------------------ the three families

def family_of(rgb: tuple[int, int, int], atrium: dict[str, tuple[int, int, int]]) -> str:
    if rgb in STRUCTURAL:
        return "structural"
    if rgb in SEMANTIC:
        return "semantic"
    h, s, _ = hsl(rgb)
    accent_h = hsl(atrium["accent"])[0]
    gold_h = hsl(atrium["gold"])[0]
    offset = min(abs(h - accent_h), 1 - abs(h - accent_h)) * 360
    gold_offset = min(abs(h - gold_h), 1 - abs(h - gold_h)) * 360
    if s >= 0.12 and offset <= 42:
        return "accent"
    if s >= 0.12 and gold_offset <= 22:
        return "gold"
    return "field"


def transfer(rgb: tuple[int, int, int], family: str,
             atrium: dict[str, tuple[int, int, int]],
             target: dict[str, tuple[int, int, int]]) -> tuple[int, int, int]:
    """Keep the colour's lightness and how tinted it is; take the target family's hue.

    A colour is only ever re-hued, never re-lit: a shade that was dark stays dark, a hairline stays
    a hairline, and a tint keeps the strength of tint it had. What changes is the hue it is tinted
    towards — the palette's accent, its gold, or the field it sits on. A palette with a near-grey
    accent (noir's near-white) therefore produces near-grey tints rather than a colour invented
    out of an arbitrary hue.
    """
    if family == "semantic":
        return rgb

    _, base_s, base_l = hsl(rgb)

    if family in ("accent", "gold"):
        key = "accent" if family == "accent" else "gold"
        anchor, old_anchor = target[key], atrium[key]
    else:
        # field: dark greys take the field's hue, mid greys the panel's, light ones the text's
        if base_l <= 0.17:
            anchor, old_anchor = target["bg"], atrium["bg"]
        elif base_l <= 0.62:
            anchor, old_anchor = target["panel"], atrium["panel"]
        else:
            anchor, old_anchor = target["text"], atrium["text"]

    a_h, a_s, _ = hsl(anchor)
    _, o_s, _ = hsl(old_anchor)
    # how tinted the palette's own anchor is, against the green it replaced: a palette that is
    # neutral there gets neutral tints, one that is more chromatic keeps the base's own strength
    scale = min(1.0, (a_s / o_s)) if o_s > 0.02 else 1.0
    return from_hsl(a_h, base_s * scale, base_l)


# ------------------------------------------------------------------------------ the rewrite

def collect(body: str) -> list[tuple[str, str, tuple[int, int, int], float]]:
    """Distinct colour literals in the stylesheet body, as (kind, text, rgb, alpha)."""
    found: dict[tuple, tuple[str, str, tuple[int, int, int], float]] = {}

    for match in HEX_RE.finditer(body):
        rgb, alpha = to_rgb(match.group(0))
        key = ("hex", rgb, alpha)
        found.setdefault(key, ("hex", match.group(0), rgb, alpha))

    for match in RGB_RE.finditer(body):
        rgb = (int(match.group(1)), int(match.group(2)), int(match.group(3)))
        alpha = float(match.group(4)) if match.group(4) else 1.0
        key = ("rgb", rgb, alpha)
        found.setdefault(key, ("rgb", match.group(0), rgb, alpha))

    return list(found.values())


def variable(rgb: tuple[int, int, int]) -> str:
    return "--c-" + rgb_to_hex(rgb)[1:]


def replacement(rgb: tuple[int, int, int], alpha: float, family: str) -> str:
    if family in ("semantic", "structural"):
        return ""
    name = f"var({variable(rgb)})"
    if alpha >= 0.999:
        return name
    return f"color-mix(in srgb, {name} {round(alpha * 100)}%, transparent)"


def rewrite(body: str, families: dict[tuple[int, int, int], str]) -> str:
    def swap_hex(match: re.Match) -> str:
        rgb, alpha = to_rgb(match.group(0))
        out = replacement(rgb, alpha, families.get(rgb, "semantic"))
        return out or match.group(0)

    def swap_rgb(match: re.Match) -> str:
        rgb = (int(match.group(1)), int(match.group(2)), int(match.group(3)))
        alpha = float(match.group(4)) if match.group(4) else 1.0
        out = replacement(rgb, alpha, families.get(rgb, "semantic"))
        return out or match.group(0)

    body = HEX_RE.sub(swap_hex, body)
    return RGB_RE.sub(swap_rgb, body)


ROOT_ALIASES: list[tuple[str, tuple[int, int, int], float]] = []


def hex_to_rgb(name: str) -> tuple[int, int, int]:
    return (int(name[0:2], 16), int(name[2:4], 16), int(name[4:6], 16))


def emit_css(tokens: list[dict[str, str]], var_families: dict[str, str]) -> str:
    atrium = anchors(tokens[0])
    themed = sorted(var_families, key=lambda name: (var_families[name], luminance(hex_to_rgb(name))))

    lines = [
        "/* ============================================================",
        "   Forever Exiled — the preview's palettes",
        "",
        "   Generated by tools/make_preview_palettes.py from ThemeTokens.g.cs and",
        "   preview/styles.css. Do not edit by hand — re-run the tool.",
        "",
        "   styles.css asks for every chrome and accent colour as var(--c-<original hex>).",
        "   The name records the colour that literal used to be, so the block below for",
        "   atrium is that literal and the green preview is unchanged; the other ten",
        "   re-express each colour in their own palette. PoE's own colours (rarity,",
        "   damage types, the item frame) are not here: they are the same in every",
        "   theme and stay literal in styles.css.",
        "   ============================================================ */",
        "",
    ]

    for index, palette in enumerate(tokens):
        selector = ':root, html[data-theme="atrium"]' if index == 0 else f'html[data-theme="{palette["Id"]}"]'
        target = anchors(palette)
        lines.append(f"/* {palette['Label']} — {palette['Tag']} */")
        lines.append(selector + " {")
        for name in themed:
            family = var_families[name]
            rgb = hex_to_rgb(name)
            value = rgb if index == 0 else transfer(rgb, family, atrium, target)
            lines.append(f"  --c-{name}: {rgb_to_hex(value)};")
        lines.append("")
        # type on an accent fill: white is wrong on honey or noir, so this comes from the token
        lines.append(f"  --ink: {palette['AccentInk']};")
        for alias, rgb, alpha in ROOT_ALIASES:
            keys = {f"{rgb[0]:02x}{rgb[1]:02x}{rgb[2]:02x}"}
            name = keys.pop()
            if name not in var_families:
                continue
            value = f"var(--c-{name})" if alpha >= 0.999 else \
                f"color-mix(in srgb, var(--c-{name}) {round(alpha * 100)}%, transparent)"
            lines.append(f"  {alias}: {value};")
        lines.append("}")
        lines.append("")

    return "\n".join(lines)


def emit_js(tokens: list[dict[str, str]]) -> str:
    entries = []
    for palette in tokens:
        swatches = [palette["Bg"], palette["Panel"], palette["Accent"], palette["Gold"], palette["Mod"]]
        entries.append({
            "id": palette["Id"],
            "label": palette["Label"],
            "tag": palette["Tag"],
            "swatches": swatches,
        })
    body = json.dumps(entries, indent=2)
    return (
        "/* Generated by tools/make_preview_palettes.py — do not edit by hand.\n"
        "   The eleven palettes, in the order the app lists them, with the five colours the\n"
        "   picker shows for each. app.js renders the swatches from this. */\n"
        f"window.FE_THEMES = {body};\n"
    )


ROOT_VAR_RE = re.compile(r"(--[a-z0-9-]+)\s*:\s*(#[0-9a-fA-F]{3,8}|rgba?\([^)]*\))\s*;")


def root_vars(root_block: str) -> list[tuple[str, tuple[int, int, int], float]]:
    """The named colours styles.css declares, which other rules then use by name."""
    out = []
    for match in ROOT_VAR_RE.finditer(root_block):
        literal = match.group(2)
        if literal.startswith("#"):
            rgb, alpha = to_rgb(literal)
        else:
            m = RGB_RE.match(literal)
            rgb = (int(m.group(1)), int(m.group(2)), int(m.group(3)))
            alpha = float(m.group(4)) if m.group(4) else 1.0
        out.append((match.group(1), rgb, alpha))
    return out


def build() -> dict[str, object]:
    """Everything the run produces, without writing: the rewritten stylesheet, the palette
    stylesheet, the palette list, and the counts to report."""
    tokens = read_tokens()
    atrium = anchors(tokens[0])
    text = STYLES.read_text(encoding="utf-8")
    root = ROOT_RE.search(text)
    if root is None:
        raise SystemExit("preview/styles.css has no :root block")
    head, body = text[:root.end()], text[root.end():]

    # what the stylesheet still spells out, plus the colours it has already turned into variables
    literals = collect(body)
    families: dict[tuple[int, int, int], str] = {}
    for _, _, rgb, _ in literals:
        families.setdefault(rgb, family_of(rgb, atrium))

    named = root_vars(root.group(0))
    ROOT_ALIASES[:] = named
    for _, rgb, _ in named:
        families.setdefault(rgb, family_of(rgb, atrium))

    var_families: dict[str, str] = {}
    for name in set(re.findall(r"--c-([0-9a-f]{6})\b", text)):
        var_families[name] = family_of(hex_to_rgb(name), atrium)
    for name, rgb, _ in named:
        if families.get(rgb) in ("accent", "gold", "field"):
            key = f"{rgb[0]:02x}{rgb[1]:02x}{rgb[2]:02x}"
            var_families.setdefault(key, families[rgb])

    counts: dict[str, int] = {}
    for family in var_families.values():
        counts[family] = counts.get(family, 0) + 1

    return {
        "styles": head + rewrite(body, families),
        "css": emit_css(tokens, var_families),
        "js": emit_js(tokens),
        "tokens": tokens,
        "var_families": var_families,
        "families": families,
    }


def main() -> int:
    report = "--report" in sys.argv
    result = build()

    if report:
        tokens = result["tokens"]
        var_families = result["var_families"]
        atrium = anchors(tokens[0])
        print(f"{len(var_families)} palette variables")
        for palette in tokens[1:]:
            if palette["Id"] not in ("violet", "honey", "noir", "steel", "crimson"):
                continue
            target = anchors(palette)
            print(f"\n--- {palette['Label']} ({palette['Tag']})")
            for name in sorted(var_families, key=lambda n: luminance(hex_to_rgb(n))):
                family = var_families[name]
                print(f"   #{name} {family:8s} -> "
                      f"{rgb_to_hex(transfer(hex_to_rgb(name), family, atrium, target))}")
        return 0

    STYLES.write_text(result["styles"], encoding="utf-8")
    PALETTES_CSS.write_text(result["css"], encoding="utf-8")
    PALETTES_JS.write_text(result["js"], encoding="utf-8")

    var_families = result["var_families"]
    families = result["families"]
    counts: dict[str, int] = {}
    for family in var_families.values():
        counts[family] = counts.get(family, 0) + 1

    print(f"preview/styles.css: {len(var_families)} palette variables — "
          f"{counts.get('field', 0)} field, {counts.get('accent', 0)} accent, "
          f"{counts.get('gold', 0)} gold; "
          f"{len([f for f in families.values() if f == 'semantic'])} colours left literal "
          "(PoE's own, white/black overlays)")
    print(f"preview/palettes.css: {len(result['tokens'])} palettes")
    print(f"preview/palettes.js: {len(result['tokens'])} entries")
    return 0


if __name__ == "__main__":
    sys.exit(main())
