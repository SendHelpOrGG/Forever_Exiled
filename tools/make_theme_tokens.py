#!/usr/bin/env python3
"""Generate src/ForeverExiled.App/Theming/ThemeTokens.g.cs from the design study.

The ten palettes live in preview/designs/designs.css (the Atrium study on 8081) and are read
straight out of it, so the palettes the app ships and the palettes the study shows are the same
numbers — there is no second copy to drift. The eleventh, the green the app has always worn, is
stated below (ATRIUM) because the app owns it rather than the study.

Two translations happen on the way out, because the study writes its lines as rgba tints over the
panel and the app wants opaque colours:

    line / line2   rgba(...) composited over the palette's own panel
    glass          dropped: the app derives its glass from panel + alpha in ThemeCatalog

    /path/to/python tools/make_theme_tokens.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CSS = ROOT / "preview" / "designs" / "designs.css"
JS = ROOT / "preview" / "designs" / "designs.js"
OUT = ROOT / "src" / "ForeverExiled.App" / "Theming" / "ThemeTokens.g.cs"

# The study does not paint every palette's values the same way: in crimson, violet, noir and steel the
# numbers take the palette's gold, while in azure the accent carries them and no gold appears at all.
# Those choices are in the stylesheet, not in the tokens, so they are read from it too — otherwise the
# app would have to guess, and noir would come out with no gold anywhere.
GOLD_RULES = (
    ("Kicker", ("a-kicker",)),
    ("Values", ("a-stats",)),
    ("Percent", ("a-cardpct", "a-notrow b")),
    ("Highlight", ("a-target", "fx-route", "route.best")),
    ("TipHead", ("a-tiphead",)),
    ("Bars", ("a-notrow i", "bar i")),
    ("Selected", ("a-card.on", "a-card.on")),
)

# the app's present palette is the eleventh entry: the study's ten are additions, not a replacement
ATRIUM = dict(
    label="Atrium",
    tag="The app's own green",
    bg="#0D1319", panel="#161E27", line="#26313D", line2="#33404E",
    accent="#3FAE7A", soft="#4CC38A", hi="#4CC98E", lo="#2F8B60", ink="#F2FFF9",
    gold="#D59D40", goldSoft="#E7C55E", note="#E7C55E", mod="#8888FF",
    text="#E7ECF2", muted="#A2AEBB", faint="#6C7A89",
    # the green is not in the study, so it takes the shape the study's own first palette has
    gold_kicker=True, gold_values=True, gold_percent=True,
    gold_highlight=True, gold_tip_head=False, gold_bars=True, gold_selected=True,
)


def hex_to_rgb(value: str) -> tuple[int, int, int]:
    value = value.strip().lstrip("#")
    if len(value) == 8:            # #AARRGGBB, as the study writes its tints
        value = value[2:]
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def rgb_to_hex(rgb: tuple[float, float, float]) -> str:
    return "#%02X%02X%02X" % tuple(max(0, min(255, round(c))) for c in rgb)


def parse_color(value: str) -> tuple[tuple[int, int, int], float]:
    """'#ff4d5e' or 'rgba(255, 190, 194, .14)' -> (rgb, alpha)."""
    value = value.strip()
    if value.startswith("#"):
        return hex_to_rgb(value), 1.0
    match = re.match(r"rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)\s*(?:,\s*([\d.]+)\s*)?\)", value)
    if not match:
        raise SystemExit(f"cannot read colour {value!r}")
    r, g, b = (float(match.group(i)) for i in (1, 2, 3))
    alpha = float(match.group(4)) if match.group(4) else 1.0
    return (r, g, b), alpha


def over(top: str, bottom: str) -> str:
    """Composite a (possibly translucent) colour onto an opaque one."""
    (tr, tg, tb), alpha = parse_color(top)
    (br, bg, bb), _ = parse_color(bottom)
    return rgb_to_hex((tr * alpha + br * (1 - alpha),
                       tg * alpha + bg * (1 - alpha),
                       tb * alpha + bb * (1 - alpha)))


RULE_RE = re.compile(r"([^{}]+)\{([^}]*)\}", re.S)


def gold_usage(css: str, pid: str) -> dict[str, bool]:
    """Which parts of a palette the study paints with its gold, read off its own rules."""
    flags = {name: False for name, _ in GOLD_RULES}
    for selector, body in RULE_RE.findall(css):
        if f".t-{pid}" not in selector:
            continue
        if "--gold:" in body or "--warm:" in body:
            continue                      # the palette's own variable block, not a use of it
        if "var(--gold" not in body and "var(--warm" not in body:
            continue
        selector = " ".join(selector.split())
        for name, needles in GOLD_RULES:
            if any(needle in selector for needle in needles):
                flags[name] = True
    return {
        "gold_kicker": flags["Kicker"],
        "gold_values": flags["Values"],
        "gold_percent": flags["Percent"],
        "gold_highlight": flags["Highlight"],
        "gold_tip_head": flags["TipHead"],
        "gold_bars": flags["Bars"],
        "gold_selected": flags["Selected"],
    }


def palette_from_css(pid: str, block: str) -> dict[str, str]:
    tokens = {name: value.strip() for name, value in re.findall(r"--([\w-]+):\s*([^;]+);", block)}
    panel = tokens["panel"]
    # azure states its warm accent as --warm/--warm-soft; the rest call it gold
    gold = tokens.get("gold") or tokens["warm"]
    gold_soft = tokens.get("gold-soft") or tokens["warm-soft"]
    return dict(
        bg=tokens["bg"],
        panel=panel,
        line=over(tokens["line"], panel),
        line2=over(tokens["line2"], panel),
        accent=tokens["accent"],
        soft=tokens["accent-soft"],
        hi=tokens["accent-hi"],
        lo=tokens["accent-lo"],
        ink=tokens["accent-ink"],
        gold=gold,
        goldSoft=gold_soft,
        note=tokens["note"],
        mod=tokens["mod"],
        text=tokens["text"],
        muted=tokens["muted"],
        faint=tokens["faint"],
    )


def collect() -> list[dict[str, str]]:
    css = CSS.read_text(encoding="utf-8")
    js = JS.read_text(encoding="utf-8")

    order = re.findall(
        r"id: '(\w+)', layout: 'atrium', theme: '\w+', name: 'Atrium · ([^']+)', tag: '([^']+)'", js)
    blocks = {m.group(1): m.group(2) for m in re.finditer(r"\.m-atrium\.t-([a-z]+)\s*\{([^}]*)\}", css)}

    entries = [dict(id="atrium", **ATRIUM)]
    for pid, label, tag in order:
        if pid not in blocks:
            raise SystemExit(f"the study has no palette block for {pid}")
        entries.append(dict(id=pid, label=label, tag=tag,
                            **palette_from_css(pid, blocks[pid]),
                            **gold_usage(css, pid)))
    return entries


def emit(entries: list[dict[str, str]]) -> str:
    lines = [
        "// <auto-generated>",
        "//     Generated by tools/make_theme_tokens.py from preview/designs/designs.css.",
        "//     Do not edit by hand — re-run the tool.",
        "// </auto-generated>",
        "namespace ForeverExiled.App.Theming;",
        "",
        "/// <summary>",
        "/// One palette exactly as the study states it: the field, the panel, the accent family, the two",
        "/// secondary colours the app paints its values with, and the type ramp. Lines are already",
        "/// composited over the panel — the study tints them, the app stores opaque colours.",
        "///",
        "/// Declared beside the catalog rather than inside it: the picker's items, the manager and the",
        "/// converters all name this type, and a nested one would only be reachable as",
        "/// ThemeCatalog.ThemeTokens.",
        "/// </summary>",
        "public sealed record ThemeTokens(",
        "    string Id, string Label, string Tag,",
        "    string Bg, string Panel, string Line, string Line2,",
        "    string Accent, string AccentSoft, string AccentHi, string AccentLo, string AccentInk,",
        "    string Gold, string GoldSoft, string Note, string Mod,",
        "    string Text, string Muted, string Faint,",
        "    bool GoldKicker, bool GoldValues, bool GoldPercent,",
        "    bool GoldHighlight, bool GoldTipHead, bool GoldBars, bool GoldSelected);",
        "",
        "public static partial class ThemeCatalog",
        "{",
        "    /// <summary>Every palette the app can wear, in the order the study shows them.</summary>",
        "    public static readonly ThemeTokens[] Tokens =",
        "    {",
    ]
    for e in entries:
        values = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in e.items()}
        lines.append(
            '        new("{id}", "{label}", "{tag}",\n'
            '            "{bg}", "{panel}", "{line}", "{line2}",\n'
            '            "{accent}", "{soft}", "{hi}", "{lo}", "{ink}",\n'
            '            "{gold}", "{goldSoft}", "{note}", "{mod}",\n'
            '            "{text}", "{muted}", "{faint}",\n'
            '            {gold_kicker}, {gold_values}, {gold_percent},\n'
            '            {gold_highlight}, {gold_tip_head}, {gold_bars}, {gold_selected}),'.format(**values))
    lines += ["    };", "}", ""]
    return "\n".join(lines)


def main() -> int:
    entries = collect()
    OUT.write_text(emit(entries), encoding="utf-8")
    print(f"{OUT.relative_to(ROOT)}  {len(entries)} palettes")
    for e in entries:
        print(f"  {e['id']:9s} {e['label']:11s} bg {e['bg']}  accent {e['accent']}  line {e['line']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
