#!/usr/bin/env python3
"""The preview's eleven palettes, generated from the app's tokens.

The 8080 preview is drawn with the study's own stylesheet — preview/designs/designs.css, linked
rather than copied, so the frame cannot drift from the frame the app was built from. That stylesheet
carries ten palettes and no green: the ten are the study's, the eleventh is the app's own. This tool
writes the two things that would otherwise be typed twice:

  preview/palettes.js   the picker's eleven tiles — id, label, tag and the seven swatches shown
  preview/atrium.css    the `.m-atrium.t-atrium` block between its generated markers, derived from
                        the app's first ThemeTokens entry
  Theming/ThemeSwatches.g.cs
                        the same seven colours per palette for the app's own picker, so the tile in
                        Settings and the tile in the preview are drawn from one table

Both come out of src/ForeverExiled.App/Theming/ThemeTokens.g.cs, which is itself generated from the
study, so the preview's green is the app's green and cannot be edited into disagreement.

    python3 tools/make_preview_palettes.py           # write
    python3 tools/make_preview_palettes.py --check   # exit 1 if either output is stale
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOKENS = ROOT / "src" / "ForeverExiled.App" / "Theming" / "ThemeTokens.g.cs"
PALETTES_JS = ROOT / "preview" / "palettes.js"
ATRIUM_CSS = ROOT / "preview" / "atrium.css"

SWATCHES_CS = ROOT / "src" / "ForeverExiled.App" / "Theming" / "ThemeSwatches.g.cs"
DESIGNS_JS = ROOT / "preview" / "designs" / "designs.js"

BEGIN = "/* <generated:palette-atrium> */"
END = "/* </generated:palette-atrium> */"

ENTRY_RE = re.compile(r'new\(\s*(.*?)\)\s*,\s*\n', re.S)
STRING_RE = re.compile(r'"([^"]*)"')

FIELDS = ["Id", "Label", "Tag", "Bg", "Panel", "Line", "Line2", "Accent", "AccentSoft",
          "AccentHi", "AccentLo", "AccentInk", "Gold", "GoldSoft", "Note", "Mod",
          "Text", "Muted", "Faint"]


def read_tokens() -> list[dict[str, str]]:
    text = TOKENS.read_text(encoding="utf-8")
    start = text.index("Tokens =")
    body = text[start:]
    out = []
    for match in ENTRY_RE.finditer(body):
        values = STRING_RE.findall(match.group(1))
        if len(values) != len(FIELDS):
            continue
        out.append(dict(zip(FIELDS, values)))
    return out


def rgb(value: str) -> tuple[int, int, int]:
    value = value.lstrip("#")
    return int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16)


def rgba(value: str, alpha: float) -> str:
    r, g, b = rgb(value)
    return f"rgba({r}, {g}, {b}, {alpha:g})"


def mix(a: str, b: str, k: float) -> str:
    """k of b over a — the same arithmetic the app's catalog uses to derive a surface."""
    ar, ag, ab = rgb(a)
    br, bg, bb = rgb(b)
    return "#{:02x}{:02x}{:02x}".format(
        round(ar + (br - ar) * k), round(ag + (bg - ag) * k), round(ab + (bb - ab) * k))


VARIANT_RE = re.compile(r"id: '([a-z]+)',.*?sw: \[([^\]]*)\]", re.S)


def study_swatches() -> dict[str, list[str]]:
    """The seven colours the study shows for each of its ten palettes.

    They are not derivable from the token table: the study's swatches put the notable colour where a
    token reading would put the gold, and it is the study's tile a reader compares against. Reading
    them from designs.js keeps that working while the study is the reference.
    """
    out: dict[str, list[str]] = {}
    text = DESIGNS_JS.read_text(encoding="utf-8")
    for match in VARIANT_RE.finditer(text):
        colours = [c.strip().strip("'") for c in match.group(2).split(",") if c.strip()]
        if len(colours) >= 5:
            out[match.group(1)] = colours
    return out


def swatch_sets(tokens: list[dict[str, str]]) -> dict[str, list[str]]:
    """Seven colours per palette, in the app's order.

    The ten come from the study. The app's green is not in the study, so it is built in the same
    roles the study uses — field, panel, chrome, its light, notables, modifiers, gold — out of the
    app's own tokens.
    """
    study = study_swatches()
    out: dict[str, list[str]] = {}
    for index, t in enumerate(tokens):
        if index == 0:
            out[t["Id"]] = [t["Bg"], t["Panel"], t["Accent"], t["AccentSoft"], t["Note"], t["Mod"], t["Gold"]]
        else:
            if t["Id"] not in study:
                raise SystemExit(f"designs.js has no swatches for {t['Id']}")
            out[t["Id"]] = study[t["Id"]]
    return out


def green_block(tokens: list[dict[str, str]]) -> str:
    """The app's own palette, expressed in the variables designs.css reads.

    The ten study palettes derive their glass from the panel, their rules from a tint of their own
    light, and their glow from the accent; the green does the same, so it behaves like a sibling of
    the ten rather than a separate scheme bolted on.
    """
    t = tokens[0]
    glass_hi = mix(t["Panel"], t["Line"], 0.25)
    lines = [
        BEGIN,
        "/* the app's own palette — the study's ten begin at crimson, so this one is the app's. Values",
        "   are ThemeTokens.g.cs entry one, mapped onto the variables designs.css reads. */",
        ".m-atrium.t-atrium {",
        f"  --accent: {t['Accent']}; --accent-soft: {t['AccentSoft']}; --accent-hi: {t['AccentHi']}; "
        f"--accent-lo: {t['AccentLo']}; --accent-ink: {t['AccentInk']};",
        f"  --gold: {t['Gold']}; --gold-soft: {t['GoldSoft']};",
        f"  --bg: {t['Bg']}; --panel: {t['Panel']};",
        f"  --glass: {rgba(t['Panel'], 0.72)}; --glass-hi: {rgba(glass_hi, 0.55)}; "
        f"--glass-on: {rgba(t['Line'], 0.78)}; --glass-sel: {rgba(t['Line'], 0.55)};",
        f"  --glow: {rgba(t['Accent'], 0.85)}; --halo: {rgba(t['Accent'], 0.17)};",
        f"  --v55: {rgba(t['Bg'], 0.55)}; --v70: {rgba(t['Bg'], 0.70)}; "
        f"--v86: {rgba(t['Bg'], 0.86)}; --v95: {rgba(t['Bg'], 0.95)};",
        f"  --line: {rgba(t['AccentSoft'], 0.14)}; --line2: {rgba(t['AccentSoft'], 0.26)};",
        f"  --note: {t['Note']}; --mod: {t['Mod']};",
        f"  --text: {t['Text']}; --muted: {t['Muted']}; --faint: {t['Faint']};",
        "}",
        "",
        "/* the gold lands on values and notables, never on a surface — the ten's contract */",
        ".m-atrium.t-atrium .a-kicker,",
        ".m-atrium.t-atrium .a-stats .stat:first-child .num,",
        ".m-atrium.t-atrium .a-cardpct,",
        ".m-atrium.t-atrium .a-target,",
        ".m-atrium.t-atrium .fx-route.best b,",
        ".m-atrium.t-atrium .a-notrow b { color: var(--gold); }",
        ".m-atrium.t-atrium .a-stats .val { color: var(--gold-soft); }",
        ".m-atrium.t-atrium .a-notrow i { background: linear-gradient(90deg, var(--gold), var(--gold-soft)); opacity: .95; }",
        ".m-atrium.t-atrium .a-card.on { box-shadow: 0 0 0 1px var(--gold), 0 22px 44px -26px var(--glow); }",
        f".m-atrium.t-atrium .a-gem {{ border-color: {rgba(t['Gold'], 0.4)}; }}",
        END,
    ]
    return "\n".join(lines)


def palettes_js(tokens: list[dict[str, str]], swatches: dict[str, list[str]]) -> str:
    entries = [{
        "id": t["Id"],
        "label": t["Label"],
        "tag": t["Tag"],
        "swatches": swatches[t["Id"]],
    } for t in tokens]
    body = json.dumps(entries, indent=2)
    return (
        "/* Generated by tools/make_preview_palettes.py from ThemeTokens.g.cs — do not edit by hand.\n"
        "   The eleven palettes in the order the app lists them, with the seven colours the settings\n"
        "   picker shows for each. atrium.js draws the tiles from this. */\n"
        f"window.FE_THEMES = {body};\n"
    )


def swatches_cs(tokens: list[dict[str, str]], swatches: dict[str, list[str]]) -> str:
    lines = [
        "// <auto-generated>",
        "//     Generated by tools/make_preview_palettes.py from designs.js and ThemeTokens.g.cs.",
        "//     Do not edit by hand — re-run the tool.",
        "// </auto-generated>",
        "#nullable enable",
        "",
        "namespace ForeverExiled.App.Theming;",
        "",
        "/// <summary>",
        "/// The seven colours each palette is shown by, in the order the study's own tiles show them: field,",
        "/// panel, chrome, the chrome's light, notables, modifiers, gold. The app's Settings picker and the",
        "/// browser preview draw the same seven because they read the same table.",
        "/// </summary>",
        "public static class ThemeSwatches",
        "{",
        "    public static readonly IReadOnlyDictionary<string, string[]> ById =",
        "        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)",
        "        {",
    ]
    for t in tokens:
        colours = ", ".join(f'"{c}"' for c in swatches[t["Id"]])
        lines.append(f'            ["{t["Id"]}"] = new[] {{ {colours} }},')
    lines += [
        "        };",
        "",
        "    /// <summary>A palette's swatches, or the app's own green when an unknown id is asked for.</summary>",
        "    public static string[] Of(string? id) =>",
        "        id is not null && ById.TryGetValue(id, out var colours) ? colours : ById[\"atrium\"];",
        "}",
        "",
    ]
    return "\n".join(lines)


def build() -> dict[str, str]:
    """What a run produces, without writing: the picker data and the green palette block."""
    tokens = read_tokens()
    if not tokens:
        raise SystemExit("ThemeTokens.g.cs has no palettes — run tools/make_theme_tokens.py first")
    css = ATRIUM_CSS.read_text(encoding="utf-8")
    if BEGIN not in css or END not in css:
        raise SystemExit("preview/atrium.css has lost its generated-palette markers")
    head, rest = css.split(BEGIN, 1)
    _, tail = rest.split(END, 1)
    swatches = swatch_sets(tokens)
    return {
        "js": palettes_js(tokens, swatches),
        "css": head + green_block(tokens) + tail,
        "cs": swatches_cs(tokens, swatches),
    }


def main(argv: list[str]) -> int:
    built = build()
    stale = [
        (path, built[key])
        for path, key in ((PALETTES_JS, "js"), (ATRIUM_CSS, "css"), (SWATCHES_CS, "cs"))
        if not path.exists() or path.read_text(encoding="utf-8") != built[key]
    ]

    if "--check" in argv:
        for path, _ in stale:
            print(f"{path.relative_to(ROOT)} is out of date — re-run tools/make_preview_palettes.py")
        if not stale:
            print("the preview's palettes and the app's swatches match the tokens")
        return 1 if stale else 0

    for path, text in stale:
        path.write_text(text, encoding="utf-8")
        print(f"wrote {path.relative_to(ROOT)}")
    if not stale:
        print("already up to date")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
