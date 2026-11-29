#!/usr/bin/env python3
"""Static checks for the theme system.

The app wears eleven palettes: the green it has always had, and the ten the design study in
preview/designs shows. There is no .NET SDK in the sandbox, so this is the closest thing to running
it — it checks the things that would either fail to compile, silently do nothing at runtime, or
render something unreadable:

  1. the generated token table is in sync with the study, and every palette is complete;
  2. every key a palette declares is a key it actually builds (and nothing else) — a declared but
     unbuilt key is a control that paints transparent;
  3. the palettes are legible: type on the field, muted type, the accent, and dark ink on an accent
     fill all clear a contrast floor — in every one of the eleven, not just the one on screen;
  4. the palettes are actually eleven different looks, not eleven names for one;
  5. no view or style reaches for a palette colour with StaticResource — that would keep the old
     palette after a switch — and no view hard-codes a colour;
  6. the plumbing is connected: settings persist the choice, the app installs it before the first
     frame, the picker applies it and marks the active swatch.

    /path/to/python tools/check_themes.py
"""



import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src" / "ForeverExiled.App"
TOKENS_FILE = APP / "Theming" / "ThemeTokens.g.cs"
CATALOG = APP / "Theming" / "ThemeCatalog.cs"
MANAGER = APP / "Theming" / "ThemeManager.cs"
SETTINGS_MODEL = ROOT / "src" / "ForeverExiled.Core" / "Models" / "AppSettings.cs"
SETTINGS_VM = APP / "ViewModels" / "MainViewModel.Settings.cs"
SETTINGS_VIEW = APP / "Views" / "SettingsView.xaml"
APP_CODE = APP / "App.xaml.cs"
STYLES = APP / "Themes" / "Styles.xaml"

failures: list[str] = []

#: the ten the study draws, plus the app's own green
EXPECTED = ["atrium", "crimson", "violet", "azure", "cyan", "noir", "neon", "ember", "rose", "honey", "steel"]

#: fields of ThemeTokens, in the order the generated constructor takes them
FIELDS = ["Id", "Label", "Tag", "Bg", "Panel", "Line", "Line2", "Accent", "AccentSoft", "AccentHi",
          "AccentLo", "AccentInk", "Gold", "GoldSoft", "Note", "Mod", "Text", "Muted", "Faint"]

#: (foreground, background, floor) — floors are the WCAG small-text 4.5, the large/graphic 3.0,
#: and the app's own bold-on-accent minimum, which the green has always been a shade under.
CONTRAST = [
    ("Text", "Bg", 7.0),
    ("Muted", "Bg", 4.5),
    ("Faint", "Bg", 3.0),
    ("Accent", "Bg", 3.0),
    ("AccentInk", "Accent", 2.5),
]


def fail(message: str) -> None:
    failures.append(message)


# ----------------------------------------------------------------- contrast arithmetic

def _channel(value: int) -> float:
    srgb = value / 255
    return srgb / 12.92 if srgb <= 0.04045 else ((srgb + 0.055) / 1.055) ** 2.4


def luminance(hex_colour: str) -> float:
    value = hex_colour.lstrip("#")
    if len(value) == 8:
        value = value[2:]
    r, g, b = (int(value[i:i + 2], 16) for i in (0, 2, 4))
    return 0.2126 * _channel(r) + 0.7152 * _channel(g) + 0.0722 * _channel(b)


def contrast(a: str, b: str) -> float:
    high, low = sorted((luminance(a), luminance(b)), reverse=True)
    return (high + 0.05) / (low + 0.05)


# ------------------------------------------------------------------ the generated table

def read_tokens() -> list[dict[str, str]]:
    text = TOKENS_FILE.read_text(encoding="utf-8")
    rows: list[dict[str, str]] = []
    for match in re.finditer(r"new\((.*?)\),", text, re.S):
        values = re.findall(r'"([^"]*)"', match.group(1))
        if len(values) != len(FIELDS):
            fail(f"ThemeTokens.g.cs: an entry has {len(values)} values, expected {len(FIELDS)}")
            continue
        rows.append(dict(zip(FIELDS, values)))
    return rows


def check_table(tokens: list[dict[str, str]]) -> None:
    ids = [t["Id"] for t in tokens]
    if ids != EXPECTED:
        fail(f"the token table is {ids} — expected the study's ten behind the app's own green {EXPECTED}")
    if len(set(ids)) != len(ids):
        fail("two palettes share an id")

    for t in tokens:
        for field in FIELDS[3:]:
            value = t[field]
            if not re.fullmatch(r"#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?", value):
                fail(f"{t['Id']}: {field} is '{value}', not a colour")
        if not t["Label"] or not t["Tag"]:
            fail(f"{t['Id']}: needs a label and the study's tag")

    accents = [t["Accent"].upper() for t in tokens]
    fields = [t["Bg"].upper() for t in tokens]
    if len(set(accents)) != len(tokens):
        fail(f"only {len(set(accents))} distinct accents across {len(tokens)} palettes")
    if len(set(fields)) != len(tokens):
        fail(f"only {len(set(fields))} distinct fields across {len(tokens)} palettes")


def check_legibility(tokens: list[dict[str, str]]) -> None:
    for t in tokens:
        for fg, bg, floor in CONTRAST:
            ratio = contrast(t[fg], t[bg])
            if ratio < floor:
                fail(f"{t['Id']}: {fg} on {bg} is {ratio:.2f}:1, under the {floor:.1f}:1 floor")


# -------------------------------------------------------------------- what a palette builds

def declared_keys(text: str) -> set[str]:
    keys: set[str] = set()
    for name in ("ColorKeys", "BrushKeys", "GradientKeys"):
        block = re.search(name + r"\s*=\s*\{(.*?)\};", text, re.S)
        if block is None:
            fail(f"ThemeCatalog: {name} is gone; the XAML guard reads it")
            continue
        for key in re.findall(r'"([A-Za-z]\w*)"', block.group(1)):
            if key in keys:
                fail(f"ThemeCatalog: '{key}' is declared twice")
            keys.add(key)
    return keys


def built_keys(text: str) -> set[str]:
    return set(re.findall(r'Put\(dict,\s*"([A-Za-z]\w*)"', text))


def check_build() -> None:
    text = CATALOG.read_text(encoding="utf-8")
    declared = declared_keys(text)
    built = built_keys(text)

    missing = sorted(declared - built)
    extra = sorted(built - declared)
    if missing:
        fail(f"ThemeCatalog: declared but never built -> {', '.join(missing)} (these paint transparent)")
    if extra:
        fail(f"ThemeCatalog: built but never declared -> {', '.join(extra)}")

    # a palette is built by one method for all eleven, so this is the whole story: if it is built
    # once, every palette has it
    if "public static ResourceDictionary Build(ThemeTokens theme)" not in text:
        fail("ThemeCatalog: Build(ThemeTokens) is the single entry point and is gone")
    if "public static ThemeTokens Default" not in text:
        fail("ThemeCatalog: no Default palette to fall back to")
    if "public static ThemeTokens? Find(" not in text:
        fail("ThemeCatalog: no Find(id), so an unknown saved id cannot fall back")


# ------------------------------------------------------------------------ the XAML layer

def check_xaml() -> None:
    catalog_text = CATALOG.read_text(encoding="utf-8")
    palette_keys = declared_keys(catalog_text)

    for path in sorted(APP.rglob("*.xaml")):
        text = path.read_text(encoding="utf-8")
        relative = path.relative_to(ROOT)

        for key in re.findall(r"\{StaticResource\s+([^}]+)\}", text):
            if key.strip() in palette_keys:
                fail(f"{relative}: '{key.strip()}' is a palette colour but is StaticResource — "
                     "it would keep the old palette after a switch")

        # a hard-coded colour cannot follow a theme at all. Black is allowed: the card shadows are
        # black in every palette, by design.
        for colour in re.findall(r'"#([0-9A-Fa-f]{6,8})"', text):
            if colour.upper() not in {"000000"}:
                fail(f"{relative}: hard-coded colour #{colour} — it will not follow the palette")

        if palette_keys and "DynamicResource" not in text and path.name != "App.xaml":
            fail(f"{relative}: asks for no DynamicResource at all — is it themed?")

    # the picker's own styles
    styles = STYLES.read_text(encoding="utf-8")
    for key in ("ThemeTile", "ThemeSwatch"):
        if f'x:Key="{key}"' not in styles:
            fail(f"Styles.xaml: the picker's '{key}' style is missing")


def check_csharp_colours() -> None:
    # These own colours that are not the app's chrome: PoE's item-rarity language (a rare name is
    # yellow in every theme), the item-art frame the jewel tooltip is drawn in, and the tooltip's own
    # line colours. Recolouring those with a palette would cost the reader the game's own signal.
    allowed = {"TagColors.g.cs", "Palette.cs", "ThemeCatalog.cs", "ThemeTokens.g.cs",
               "JewelCard.cs", "ClusterJewelCard.cs"}
    for path in sorted(APP.rglob("*.cs")):
        if path.name in allowed:
            continue
        for colour in re.findall(r'Color\.FromArgb\("#([0-9A-Fa-f]{6,8})"\)', path.read_text(encoding="utf-8")):
            fail(f"{path.relative_to(ROOT)}: hard-coded colour #{colour} — it will not follow the palette")


# ----------------------------------------------------------------------------- plumbing

def check_plumbing() -> None:
    model = SETTINGS_MODEL.read_text(encoding="utf-8")
    if not re.search(r'public string Theme \{ get; set; \} = "atrium";', model):
        fail("AppSettings: the chosen theme is not persisted (no `string Theme` with the default)")
    if "Theme" not in model:
        fail("AppSettings: nothing to remember the palette in")

    app = APP_CODE.read_text(encoding="utf-8")
    if "ThemeManager.Initialize(" not in app:
        fail("App.xaml.cs: the saved palette is never installed, so the app opens in the default")
    if app.index("ThemeManager.Initialize(") > app.index("protected override Window CreateWindow"):
        fail("App.xaml.cs: the palette is installed after the window is built — the first frame is wrong")

    manager = MANAGER.read_text(encoding="utf-8")
    for needle, why in [
        ("MergedDictionaries", "the palette never reaches the application's resources"),
        ("merged.Add(palette)", "the palette is never merged in (MergedDictionaries is an ICollection: Add only)"),
        ("merged.Remove(_palette)", "a second palette would stack up and never be replaced"),
        ("public static bool Apply(", "no Apply(id) for the picker to call"),
    ]:
        if needle not in manager:
            fail(f"ThemeManager: {why}")

    # merging order only decides precedence when two dictionaries define the same key. The palette
    # is meant to be the only owner of every colour and brush: if a themed XAML file started
    # defining one, the app would silently prefer whichever the merge order happened to favour.
    palette_keys = declared_keys(CATALOG.read_text(encoding="utf-8"))
    for path in (APP / "Themes").glob("*.xaml"):
        for key in re.findall(r'x:Key="([A-Za-z0-9_]+)"', path.read_text(encoding="utf-8")):
            if key in palette_keys:
                fail(f"Themes/{path.name}: defines '{key}', which the palette also owns — "
                     f"two owners means the merge order decides the colour")

    vm = SETTINGS_VM.read_text(encoding="utf-8")
    for needle, why in [
        ("ThemeManager.Apply(", "the picker does not repaint the app"),
        ("_settings.Theme =", "the choice is not written to the settings"),
        ("_store.SaveSettings(_settings)", "the choice is not saved"),
        ("RefreshThemeSelection()", "the active swatch is never moved"),
    ]:
        if needle not in vm:
            fail(f"MainViewModel.Settings: {why}")

    view = SETTINGS_VIEW.read_text(encoding="utf-8")
    for needle, why in [
        ('BindableLayout.ItemsSource="{Binding ThemeOptions}"', "the picker is not on the Settings page"),
        ("{Binding SettingsThemeText}", "the active palette is not named next to the picker"),
        ("{Binding Command}", "a swatch cannot be picked"),
        ("{Binding StrokeColor}", "the active swatch is not marked"),
        ("{Binding Field0}", "the swatches do not show the palette"),
    ]:
        if needle not in view:
            fail(f"SettingsView.xaml: {why}")


def check_preview() -> None:
    """The 8080 preview is the visible copy of the app, so it has to wear the same palettes.

    It is not a screenshot: it is a second implementation, and its colours were spelled out. The
    palette tool rewrote them into variables; this checks that the rewrite is still complete and
    that the generated palette blocks are the ones the tool would write today.
    """
    sys.path.insert(0, str(ROOT / "tools"))
    import make_preview_palettes as preview                       # noqa: E402

    built = preview.build()
    styles = (ROOT / "preview" / "styles.css").read_text(encoding="utf-8")
    palette_css = (ROOT / "preview" / "palettes.css").read_text(encoding="utf-8")
    palette_js = (ROOT / "preview" / "palettes.js").read_text(encoding="utf-8")

    if styles != built["styles"]:
        fail("preview/styles.css has a colour the palette tool would rewrite — "
             "re-run tools/make_preview_palettes.py")
    if palette_css != built["css"] or palette_js != built["js"]:
        fail("preview/palettes.css or palettes.js is out of date — "
             "re-run tools/make_preview_palettes.py")

    # a chrome colour left as a literal is a rule that will stay green in every theme
    body = styles[re.search(r":root \{.*?\n\}\n", styles, re.S).end():]
    leftover = set(re.findall(r"#[0-9a-fA-F]{3,8}\b|rgba?\([^)]*\)", body))
    for literal in sorted(leftover):
        rgb, _ = (preview.to_rgb(literal) if literal.startswith("#")
                  else ((int(re.match(r"rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)", literal).group(1)),
                         int(re.match(r"rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)", literal).group(2)),
                         int(re.match(r"rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)", literal).group(3))), 1.0))
        if preview.family_of(rgb, preview.anchors(preview.read_tokens()[0])) in ("accent", "gold", "field"):
            fail(f"preview/styles.css: {literal} is a palette colour still written out — "
                 "it will not follow the theme")

    tokens = preview.read_tokens()
    for palette in tokens[1:]:
        if f'html[data-theme="{palette["Id"]}"] {{' not in palette_css:
            fail(f"preview/palettes.css has no block for {palette['Id']}")
        if f'"{palette["Id"]}"' not in palette_js:
            fail(f"preview/palettes.js does not list {palette['Id']}")
        block = re.search(rf'html\[data-theme="{palette["Id"]}"\] \{{(.*?)\n\}}', palette_css, re.S)
        if block and f"--ink: {palette['AccentInk']};" not in block.group(1):
            fail(f"preview/palettes.css: {palette['Id']} does not take the palette's ink "
                 "for type on an accent fill")

    html = (ROOT / "preview" / "index.html").read_text(encoding="utf-8")
    for needle, why in [
        ('href="palettes.css"', "the preview never loads the palettes"),
        ('src="palettes.js"', "the preview never loads the palette list"),
        ('id="themeGrid"', "the preview has no appearance picker"),
    ]:
        if needle not in html:
            fail(f"preview/index.html: {why}")

    js = (ROOT / "preview" / "app.js").read_text(encoding="utf-8")
    for needle, why in [
        ("document.documentElement.dataset.theme", "the preview never switches its palette"),
        ("localStorage", "the preview never remembers the choice"),
        ("applyTheme(savedTheme())", "the preview does not open in the remembered palette"),
    ]:
        if needle not in js:
            fail(f"preview/app.js: {why}")


def check_generated_in_sync() -> None:
    """The token table is generated: if it has drifted from the study, the app and the study disagree."""
    sys.path.insert(0, str(ROOT / "tools"))
    import make_theme_tokens  # noqa: E402  (the repo's own generator)

    expected = make_theme_tokens.emit(make_theme_tokens.collect())
    actual = TOKENS_FILE.read_text(encoding="utf-8")
    if expected != actual:
        fail("ThemeTokens.g.cs is out of date — re-run tools/make_theme_tokens.py")


def main() -> int:
    if not TOKENS_FILE.exists():
        fail("Theming/ThemeTokens.g.cs is missing — run tools/make_theme_tokens.py")
        tokens: list[dict[str, str]] = []
    else:
        tokens = read_tokens()

    if tokens:
        check_table(tokens)
        check_legibility(tokens)
    check_build()
    check_xaml()
    check_csharp_colours()
    check_plumbing()
    check_generated_in_sync()
    check_preview()

    if failures:
        print(f"{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print(f"{len(tokens)} palettes · {len(declared_keys(CATALOG.read_text(encoding='utf-8')))} keys each · "
          f"contrast floors met in all of them")
    print("theme checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
