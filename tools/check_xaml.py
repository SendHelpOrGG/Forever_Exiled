#!/usr/bin/env python3
"""Static checks for the MAUI XAML layer.

Without a .NET/MAUI toolchain the XAML compiler never runs, so this script performs the
checks that would otherwise fail the build (or silently produce an empty UI):

  1. every XAML file is well formed XML
  2. every {StaticResource key} resolves to a key defined in Colors/Styles/App.xaml
  3. every {Binding path} first segment exists as a property on one of our view models /
     display items (including [ObservableProperty] generated names)
  4. every bound *Command exists (generated from [RelayCommand])
  5. every image Source="*.png" exists under Resources/Images
  6. every custom view / converter prefix maps to a real CLR type
"""
from __future__ import annotations

import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src" / "ForeverExiled.App"
NS = "{http://schemas.microsoft.com/dotnet/2021/maui}"
XNS = "{http://schemas.microsoft.com/winfx/2009/xaml}"
# The app's three selected data views use the same page-local 15% size treatment as Economy.
VIEW_SCALE = 1.15

failures: list[str] = []


def fail(message: str) -> None:
    failures.append(message)


# ------------------------------------------------------------------ C# reflection


def collect_csharp_symbols() -> tuple[set[str], set[str]]:
    properties: set[str] = set()
    commands: set[str] = set()

    for path in (ROOT / "src").rglob("*.cs"):
        text = path.read_text(encoding="utf-8")

        # [ObservableProperty] private string _fooBar = "";  ->  FooBar
        for match in re.finditer(
            r"\[ObservableProperty\][\s\S]{0,200}?private\s+[\w\.<>\?\[\]]+\s+_(\w+)\s*[;=]",
            text,
        ):
            field = match.group(1)
            properties.add(field[:1].upper() + field[1:])

        # ordinary public properties / expression bodied members
        for match in re.finditer(r"public\s+(?:override\s+|virtual\s+|sealed\s+)?[\w\.<>\?\[\],\s]+?\s(\w+)\s*(?:\{|=>)", text):
            properties.add(match.group(1))

        # [RelayCommand] async Task FooAsync(...)  -> FooCommand
        for match in re.finditer(r"\[RelayCommand[^\]]*\]\s*(?:private|public|internal)?\s*(?:async\s+)?[\w\.<>\?]+\s+(\w+)\s*\(", text):
            name = match.group(1)
            if name.endswith("Async"):
                name = name[: -len("Async")]
            commands.add(name + "Command")

        # properties that return an ICommand directly
        for match in re.finditer(r"public\s+[\w\.<>]+\s+(\w+Command)\s*(?:\{|=>)", text):
            commands.add(match.group(1))

    return properties, commands


def collect_theme_keys() -> set[str]:
    """The palettes are built in C# (Theming/ThemeCatalog.cs), so their keys are not x:Key anywhere:
    read the three declared lists instead. Missing one here would let a view ask for a colour that
    no palette defines — a silent transparent control at runtime."""
    path = APP / "Theming" / "ThemeCatalog.cs"
    if not path.exists():
        return set()
    text = path.read_text(encoding="utf-8")
    keys: set[str] = set()
    for name in ("ColorKeys", "BrushKeys", "GradientKeys"):
        block = re.search(name + r"\s*=\s*\{(.*?)\};", text, re.S)
        if block:
            keys.update(re.findall(r'"([A-Za-z]\w*)"', block.group(1)))
    return keys


def collect_resources() -> set[str]:
    keys: set[str] = set()
    for path in APP.rglob("*.xaml"):
        text = path.read_text(encoding="utf-8")
        keys.update(re.findall(r"x:Key=\"([^\"]+)\"", text))
        # implicit styles have no key but are never referenced by StaticResource
    return keys


# ---------------------------------------------------------------------- XAML walk


def strip_ns(tag: str) -> str:
    return tag.split("}", 1)[1] if "}" in tag else tag


def local_name(tag: str) -> str:
    name = strip_ns(tag)
    return name.split(":", 1)[1] if ":" in name else name


IMAGE_RE = re.compile(r"^[\w\-]+\.(png|jpg|jpeg)$")


def check_file(path: Path, keys: set[str], properties: set[str], commands: set[str]) -> None:
    relative = path.relative_to(ROOT)
    try:
        tree = ET.parse(path)
    except ET.ParseError as error:
        fail(f"{relative}: XML is not well formed -> {error}")
        return

    # single-child containers: a second child is silently dropped at runtime, which is how an
    # overlay ended up inside a ScrollView and never appeared
    single_child = {"ScrollView", "ContentView", "Frame", "RefreshView"}
    for element in tree.iter():
        tag = local_name(element.tag)
        if tag in single_child:
            # a property element (ContentView.Resources, ScrollView.Resources) is not a child
            children = [child for child in list(element)
                        if isinstance(child.tag, str) and "." not in local_name(child.tag)]
            if len(children) > 1:
                fail(f"{relative}:{tag} holds {len(children)} children - it accepts exactly one")

    # Stroke and Background are Brushes, BackgroundColor is a Color. Handing a Setter the wrong one
    # is not a compile error and not a missing key — it is a property that silently stays empty.
    brush_properties = {"Stroke", "Background"}
    for element in tree.iter():
        tag = local_name(element.tag)

        # a Setter carries the property name, not the attribute name
        if tag == "Setter":
            target = strip_ns(element.get("Property", ""))
            value = element.get("Value", "")
            match = re.fullmatch(r"\{DynamicResource\s+([^}]+)\}", value.strip())
            if match is not None:
                key = match.group(1).strip()
                is_brush_key = key in BRUSHES
                if target in brush_properties and not is_brush_key:
                    fail(f"{relative}: a Setter hands {target} the colour '{key}' — use {key}Brush")
                if target.endswith("Color") and key.endswith("Brush"):
                    fail(f"{relative}: a Setter hands {target} the brush '{key}' — use the colour key")

        for attribute, value in element.attrib.items():
            attribute_name = strip_ns(attribute)
            match = re.fullmatch(r"\{DynamicResource\s+([^}]+)\}", value.strip())
            if match is None:
                continue
            key = match.group(1).strip()
            is_brush_key = key in BRUSHES
            if attribute_name in brush_properties and not is_brush_key:
                fail(f"{relative}:{tag} {attribute_name} is a Brush but '{key}' is a colour — "
                     f"use {key}Brush or a gradient")
            if attribute_name.endswith("Color") and key.endswith("Brush"):
                fail(f"{relative}:{tag} {attribute_name} is a Color and '{key}' is a Brush")

    for element in tree.iter():
        tag = local_name(element.tag)
        for attribute, value in element.attrib.items():
            attribute_name = strip_ns(attribute)

            # 2. resources — both kinds. A palette colour is a DynamicResource (so a theme change
            #    repaints it); a style is a StaticResource. Either way the key has to exist.
            for kind in ("StaticResource", "DynamicResource"):
                for key in re.findall(r"\{" + kind + r"\s+([^\}]+)\}", value):
                    if key.strip() not in keys:
                        fail(f"{relative}:{tag} {attribute_name}: unknown {kind} '{key.strip()}'")

            # 3./4. bindings
            for expression in re.findall(r"\{Binding([^\}]*)\}", value):
                body = expression.strip()
                if not body:
                    continue
                first = body.split(",")[0].strip()
                target = property_target(first)
                if target is None:
                    continue
                if target not in properties and target not in commands:
                    fail(f"{relative}:{tag} {attribute_name}: binding target '{target}' not found in C#")
                if target.endswith("Command") and target not in commands and target not in properties:
                    fail(f"{relative}:{tag} {attribute_name}: command '{target}' is not generated")

            # 5. images - an .svg counts too: MauiImage turns Resources/Images/*.svg into
            #    <name>.png at build time, so nav_eye.png is real when nav_eye.svg exists
            if attribute_name == "Source" and IMAGE_RE.match(value):
                image = APP / "Resources" / "Images" / value
                if not image.exists() and not image.with_suffix(".svg").exists():
                    fail(f"{relative}: missing image Resources/Images/{value}")


def property_target(first: str) -> str | None:
    first = first.strip()
    if first in {".", "BindingContext", "Self"} or first.startswith("{"):
        return None
    name = first.split(".")[0].split("[")[0].strip()
    if not name or not re.match(r"^[A-Za-z_]\w*$", name):
        return None
    return name


# filled in main(): every brush key the palette can hand a Brush property
BRUSHES: set[str] = set()


def collect_gradient_keys() -> set[str]:
    """The palette's brush keys, read from the catalogue rather than kept in a second list here."""
    text = (APP / "Theming" / "ThemeCatalog.cs").read_text(encoding="utf-8")
    keys: set[str] = set()
    for block in re.findall(r"(?:GradientKeys|BrushKeys)\s*=\s*\{(.*?)\};", text, re.S):
        keys.update(re.findall(r'"([^"]+)"', block))
    return keys


def collect_style_targets() -> dict[str, str]:
    """Every keyed style's TargetType — a style worn by the wrong element crashes the page at load."""
    targets: dict[str, str] = {}
    for path in APP.rglob("*.xaml"):
        try:
            tree = parse(path)
        except Exception:
            continue  # check_file already reports the syntax problem
        for element in tree.iter():
            if local_name(element.tag) != "Style":
                continue
            key = element.get("{http://schemas.microsoft.com/winfx/2009/xaml}Key")
            if key:
                targets[key] = element.get("TargetType", "")
    return targets


def check_style_targets() -> None:
    targets = collect_style_targets()
    for path in APP.rglob("*.xaml"):
        try:
            tree = parse(path)
        except Exception:
            continue
        relative = path.relative_to(ROOT)
        for element in tree.iter():
            style = (element.get("Style") or "").strip()
            match = re.fullmatch(r"\{StaticResource\s+([A-Za-z0-9_]+)\}", style)
            if match is None:
                continue
            key = match.group(1)
            worn_by = local_name(element.tag)
            target = targets.get(key)
            if target is None:
                fail(f"{relative}: <{worn_by}> wears style '{key}' which is not defined")
            elif worn_by != target:
                fail(f"{relative}: <{worn_by}> wears style '{key}' which targets {target}")


# the app's type is the study's type: Inter in the three weights the stylesheet uses, plus the
# Windows icon face for the one glyph (the gear) that is drawn as text
ALLOWED_FAMILIES = {"Inter", "InterSemiBold", "InterBold", "Segoe MDL2 Assets"}


def family_name(data: bytes) -> str | None:
    """Name ID 1 (the family) out of a TrueType `name` table, or None if it cannot be read."""
    import struct

    count = struct.unpack(">H", data[4:6])[0]
    directory = {data[12 + 16 * i:12 + 16 * i + 4]: struct.unpack(">II", data[12 + 16 * i + 8:12 + 16 * i + 16])
                 for i in range(count)}
    if b"name" not in directory:
        return None

    offset, _ = directory[b"name"]
    _, records, strings = struct.unpack(">HHH", data[offset:offset + 6])
    found: dict[int, str] = {}
    for i in range(records):
        platform, encoding, language, name_id, length, start = struct.unpack(
            ">HHHHHH", data[offset + 6 + 12 * i:offset + 18 + 12 * i])
        if name_id != 1:
            continue
        raw = data[offset + strings + start:offset + strings + start + length]
        found.setdefault(platform, raw.decode("utf-16-be" if platform in (0, 3) else "latin-1", "replace"))
    return found.get(3) or found.get(1) or found.get(0)


def check_fonts() -> None:
    program = (APP / "MauiProgram.cs").read_text(encoding="utf-8")
    # the file name matters: MAUI Windows falls back to the file's PostScript name when Win2D cannot
    # read the family out of it, so a file called "Inter-SemiBold.ttf" would resolve as "Inter SemiBold"
    # and the label would silently fall back to the system face
    for alias, file in (("Inter", "Inter.ttf"),
                        ("InterSemiBold", "InterSemiBold.ttf"),
                        ("InterBold", "InterBold.ttf")):
        if f'fonts.AddFont("{file}", "{alias}")' not in program:
            fail(f"MauiProgram: '{file}' is not registered as '{alias}'")
        if not (APP / "Resources" / "Fonts" / file).exists():
            fail(f"Resources/Fonts: {file} is missing")

    # registering a font is only half of it: the file has to be an item the build ships, or the
    # registration points at nothing and the platform falls back without saying so
    project = (APP / "ForeverExiled.App.csproj").read_text(encoding="utf-8")
    listed = set(re.findall(r'<MauiFont\s+Include="Resources/Fonts/([^"]+)"', project))
    globbed = bool(re.search(r'<MauiFont\s+Include="Resources/Fonts/\*"', project))

    for _, file in (("Inter", "Inter.ttf"),
                    ("InterSemiBold", "InterSemiBold.ttf"),
                    ("InterBold", "InterBold.ttf")):
        if not globbed and file not in listed:
            fail(f"ForeverExiled.App.csproj: {file} is not a <MauiFont> item, so it never reaches "
                 f"the app package and every label renders in the system face")

    for font in sorted((APP / "Resources" / "Fonts").glob("*.ttf")):
        if not globbed and font.name not in listed:
            fail(f"ForeverExiled.App.csproj: Resources/Fonts/{font.name} is not a <MauiFont> item — "
                 f"a font in the folder is not a font in the build")

    # and on unpackaged Windows the font has to be beside the executable, not only in the publish
    # output: the SDK's own font target fills a package, and this app is not one
    if not re.search(r'<Content Include="Resources/Fonts/\*\.ttf">\s*\n\s*<TargetPath>', project):
        fail("ForeverExiled.App.csproj: the fonts are not copied to the build output — an unpackaged "
             "app runs from there, so MAUI finds no font file and everything renders in the system face")

    # a face must declare the weight it was drawn at, or the platform decides the family has no bold
    # and synthesises one on top of bold outlines (see tools/patch_font_weights.py)
    import struct

    for file, weight in (("Inter.ttf", 400), ("InterSemiBold.ttf", 600), ("InterBold.ttf", 700)):
        data = (APP / "Resources" / "Fonts" / file).read_bytes()
        count = struct.unpack(">H", data[4:6])[0]
        os2 = next((struct.unpack(">I", data[12 + 16 * i + 8:12 + 16 * i + 12])[0]
                    for i in range(count)
                    if data[12 + 16 * i:12 + 16 * i + 4] == b"OS/2"), None)
        declared = struct.unpack(">H", data[os2 + 4:os2 + 6])[0] if os2 else 400
        if declared != weight:
            fail(f"Resources/Fonts/{file}: declares weight {declared}, should declare {weight} "
                 f"(run python3 tools/patch_font_weights.py)")

    # the family inside the file, which is what Windows resolves "#alias" against: the platform
    # family is "Inter.ttf#Inter", so the alias, the file stem and name ID 1 have to be the same
    # string or the file loads and no glyph in it is ever used
    for alias, file in (("Inter", "Inter.ttf"),
                        ("InterSemiBold", "InterSemiBold.ttf"),
                        ("InterBold", "InterBold.ttf")):
        declared = family_name((APP / "Resources" / "Fonts" / file).read_bytes())
        if declared is not None and declared != alias:
            fail(f"Resources/Fonts/{file}: says its family is \"{declared}\", but the app asks for "
                 f"\"{alias}\" — the platform matches the name after the #, so nothing would render")

    # the picker must not go back to a wrapped FlexLayout: its lines size themselves from the
    # container, so the 34px tiles were arranged about 13px tall and drew as arches with no bottom
    # edge. controls:WrapPanel measures every child and arranges it at that size.
    panel = APP / "Views" / "PanelView.xaml"
    if panel.exists() and 'Wrap="Wrap"' in panel.read_text(encoding="utf-8"):
        fail("PanelView.xaml: a wrapped FlexLayout is back — its line height comes from the "
             "container, which squashes fixed-size children (the 34px pick tiles rendered 13px "
             "tall). Use controls:WrapPanel, which arranges each child at its own measured size")

    # a wrapped FlexLayout stretches its items across the line's cross axis by default, and MAUI
    # computes that cross size by dividing the container among the lines - so a 34px tile in a
    # three-line wrap was arranged about 13px tall: the stroke showed as an arch with no bottom and
    # every gem looked chopped. Pinning the cross axis to Start is what CSS does for free.
    for path in APP.rglob("*.xaml"):
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r"<FlexLayout\b[^>]*?Wrap=\"Wrap\"[^>]*?>", text, re.S):
            tag = match.group(0)
            if 'AlignItems="Start"' not in tag:
                row = text[:match.start()].count("\n") + 1
                fail(f"{path.relative_to(ROOT)}:{row}: wrapped FlexLayout without "
                     f'AlignItems="Start" — MAUI stretches items to a share of the container, which '
                     f"squashes fixed-size children (AlignContent=\"Start\" too, for the lines)")
            if 'AlignContent="Start"' not in tag:
                row = text[:match.start()].count("\n") + 1
                fail(f"{path.relative_to(ROOT)}:{row}: wrapped FlexLayout without "
                     f'AlignContent="Start" — the lines get stretched over the container instead of '
                     f"packing at their own height")

    # letter-spacing is stated in em, as the stylesheet states it, and applied as em by
    # Platforms/Windows/EmCharacterSpacing.cs. A pixel value here is the same mistake that made the
    # 46px title 2.9x too tight, so anything past a whole em is a pixel value that slipped back in
    for path in APP.rglob("*.xaml"):
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r'CharacterSpacing="([^"{]*)"|Property="CharacterSpacing" Value="([^"{]*)"',
                                 text):
            try:
                value = abs(float(match.group(1) or match.group(2)))
            except ValueError:
                continue
            if value > 1:
                row = text[:match.start()].count("\n") + 1
                fail(f"{path.relative_to(ROOT)}:{row}: CharacterSpacing {match.group(1) or match.group(2)} — tracking is "
                     f"in em (the study says -.04em, not -1.84px); MAUI's Windows conversion assumes "
                     f"a 16px em, so a pixel value comes out 2-3x too tight")

    # weight is the family, never the family plus FontAttributes: the bundled faces are single-style
    # families, so an attribute on top of one of them is a request to embolden it a second time
    for path in APP.rglob("*.xaml"):
        if re.search(r'FontAttributes\s*=', path.read_text(encoding="utf-8")):
            fail(f"{path.relative_to(ROOT)}: FontAttributes — pick the weight by FontFamily "
                 f"(Inter / InterSemiBold / InterBold)")

    for path in APP.rglob("*.xaml"):
        text = path.read_text(encoding="utf-8")
        used = set(re.findall(r'FontFamily="([^"]+)"', text))
        used |= set(re.findall(r'Property="FontFamily" Value="([^"]+)"', text))
        for family in used:
            if family.startswith("{"):
                continue  # a dynamic resource, checked with the other keys
            if family not in ALLOWED_FAMILIES:
                fail(f"{path.relative_to(ROOT)}: FontFamily '{family}' is not one of the app's "
                     f"faces ({', '.join(sorted(ALLOWED_FAMILIES))})")


PLATES = ("plate_clusters.jpg", "plate_watchers.jpg", "plate_rare.jpg",
          "plate_flasks.jpg", "plate_economy.jpg", "plate_settings.jpg")


def check_style_setters() -> None:
    """A style may set a property once.

    Two setters for the same property is a parse error in the app but a silent one in a text diff —
    and the way it happens is exactly how it happened here: an attribute converted to a family setter
    next to the family setter that was already there.
    """
    for path in APP.rglob("*.xaml"):
        text = path.read_text(encoding="utf-8")
        for style in re.finditer(r"<Style [^>]*>.*?</Style>", text, re.S):
            body = style.group(0).split("<Style.Triggers>")[0]
            properties = re.findall(r'<Setter Property="([^"]+)"', body)
            for prop in {item for item in properties if properties.count(item) > 1}:
                key = re.search(r'x:Key="([^"]+)"', style.group(0))
                fail(f"{path.relative_to(ROOT)}: style '{key.group(1) if key else 'implicit'}' sets "
                     f"{prop} more than once")


def check_button_corner_radii() -> None:
    """Button.CornerRadius is an integer; a fractional XAML value fails at runtime parsing."""
    for path in APP.rglob("*.xaml"):
        try:
            root = ET.parse(path).getroot()
        except ET.ParseError:
            continue  # check_file reports the malformed document

        relative = path.relative_to(ROOT)
        for element in root.iter():
            tag = local_name(element.tag)
            values: list[str] = []
            if tag == "Button" and "CornerRadius" in element.attrib:
                values.append(element.get("CornerRadius", ""))
            elif tag == "Style":
                target = element.get("TargetType", "").replace("{x:Type ", "").rstrip("}").split(":")[-1]
                if target != "Button":
                    continue
                values.extend(setter.get("Value", "") for setter in element.iter()
                              if local_name(setter.tag) == "Setter"
                              and setter.get("Property") == "CornerRadius")

            for value in values:
                value = value.strip()
                if value.startswith("{"):
                    continue  # a resource or binding supplies its value at runtime
                if not re.fullmatch(r"[+-]?\d+", value):
                    fail(f"{relative}: Button.CornerRadius '{value}' is not an integer")


def check_plates() -> None:
    """The frame keeps one painting per destination and fades between them.

    A single Image whose Source is re-pointed has nothing to draw for a frame while the new file
    decodes — the background blinks at the end of every tab change. The study keeps all six loaded
    and only moves opacity, and so must the app: one <Image> per plate, its Source a literal.
    """
    text = (APP / "Views" / "MainPage.xaml").read_text(encoding="utf-8")
    for plate in PLATES:
        if f'Source="{plate}"' not in text:
            fail(f"Views/MainPage.xaml: no <Image Source=\"{plate}\" /> — every plate must be a "
                 f"layer of its own, or the frame blinks while a re-pointed image decodes")
        if not (APP / "Resources" / "Images" / plate).exists():
            fail(f"Resources/Images/{plate} is missing")


def check_code_behind() -> None:
    for xaml in list(APP.rglob("*.xaml")):
        text = xaml.read_text(encoding="utf-8")
        if "<ResourceDictionary" in text and "x:Class" not in text:
            continue  # merged theme dictionary, no code-behind by design
        code = xaml.with_suffix(".xaml.cs")
        if not code.exists():
            fail(f"{xaml.relative_to(ROOT)}: missing code-behind {code.name}")


def check_custom_prefixes(properties: set[str], commands: set[str], keys: set[str]) -> None:
    for xaml in APP.rglob("*.xaml"):
        text = xaml.read_text(encoding="utf-8")
        prefixes = dict(re.findall(r"xmlns:(\w+)=\"clr-namespace:([^\"]+)\"", text))
        for prefix, namespace in prefixes.items():
            # resolve the namespace by its path, not its last segment: Controls lives at
            # Views/Controls, and looking for a top-level "Controls" folder failed on files
            # that had always been fine
            relative = namespace.split(";")[0]
            if relative.startswith("ForeverExiled.App."):
                relative = relative[len("ForeverExiled.App."):]
            directory = APP / relative.replace(".", "/")
            cls = namespace.split(";")[0].split(".")[-1]
            if not directory.exists() and not list(APP.rglob(cls + ".cs")):
                fail(f"{xaml.relative_to(ROOT)}: prefix '{prefix}' -> namespace '{namespace}' has no types in the tree")


def css_rule(stylesheets: list[Path], selector: str) -> str:
    """The declaration block for one selector, first match wins across the sheets."""
    for sheet in stylesheets:
        if not sheet.exists():
            continue
        text = sheet.read_text(encoding="utf-8")
        match = re.search(re.escape(selector) + r"\s*\{([^}]*)\}", text)
        if match:
            return match.group(1)
    return ""


def css_px(block: str, prop: str) -> float | None:
    match = re.search(rf"(?<![\w-]){prop}:\s*([\d.]+)px", block)
    return float(match.group(1)) if match else None


def css_padding(block: str) -> list[float] | None:
    match = re.search(r"(?<![\w-])padding:\s*([^;]+);", block)
    if not match:
        return None
    values = [float(v) for v in re.findall(r"([\d.]+)px", match.group(1))]
    if len(values) == 2:
        return [values[0], values[1], values[0], values[1]]
    return values


def scaled_view_value(value: float | None) -> float | None:
    return value * VIEW_SCALE if value is not None else None


def xaml_padding(block: str) -> list[float] | None:
    """A Thickness in CSS order (top, right, bottom, left).

    MAUI's Thickness(a, b) is horizontal then vertical, and its four-value form is left, top, right,
    bottom — the stylesheet reads top, right, bottom, left. Translating here is what lets the two be
    compared at all.
    """
    match = (re.search(r'Padding="([^"]+)"', block)
             or re.search(r'<Setter Property="Padding" Value="([^"]+)"', block))
    if not match:
        return None
    values = [float(v) for v in match.group(1).split(",")]
    if len(values) == 1:
        return [values[0]] * 4
    if len(values) == 2:
        horizontal, vertical = values
        return [vertical, horizontal, vertical, horizontal]
    if len(values) == 4:
        left, top, right, bottom = values
        return [top, right, bottom, left]
    return values


def check_header_chips() -> None:
    """The skill-header pills track the study, enlarged by the app's 15% page scale.

    The baseline stylesheet remains the measurement; the local XAML copies those values at the
    selected-view scale, and this catches either a drift in the baseline tokens or a missed scale on
    the cluster view.
    """
    sheets = [ROOT / "preview" / "designs" / "designs.css", ROOT / "preview" / "atrium.css"]
    theme = APP / "Themes" / "Atrium.xaml"
    view = APP / "Views" / "ClusterView.xaml"
    if not theme.exists() or not view.exists():
        return

    theme_text = theme.read_text(encoding="utf-8")
    view_text = view.read_text(encoding="utf-8")

    def compare(name: str, css_value: float | None, xaml_value: float | None, where: str) -> None:
        if css_value is None or xaml_value is None:
            return
        if abs(css_value - xaml_value) > 0.01:
            fail(f"{where}: {name} is {xaml_value:g} but the study's stylesheet says {css_value:g}")

    # ---- the size chips (ALL / LARGE / MEDIUM / SMALL)
    size_block = css_rule(sheets, ".m-atrium .a-size")
    compare("the size chip's text",
            css_px(size_block, "font-size"),
            _style_setter(theme_text, "ASizeLabel", "FontSize"),
            "Themes/Atrium.xaml ASizeLabel")
    chip_style = re.search(r'<Style x:Key="ASizeChip".*?</Style>', theme_text, re.S)
    compare("the size chip's vertical padding",
            (css_padding(size_block) or [None])[0],
            (xaml_padding(chip_style.group(0)) or [None])[0] if chip_style else None,
            "Themes/Atrium.xaml ASizeChip")
    compare("the size chip's horizontal padding",
            (css_padding(size_block) or [None, None])[1],
            (xaml_padding(chip_style.group(0)) or [None, None])[1] if chip_style else None,
            "Themes/Atrium.xaml ASizeChip")

    # the chips are spaced by a left margin in XAML (CSS `gap` on the row), so the two have to agree
    size_margin = re.search(r'<Border Style="\{StaticResource ClusterASizeChip\}" Margin="([\d.]+)', view_text)
    compare("the size row's gap",
            scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-sizes"), "gap")),
            float(size_margin.group(1)) if size_margin else None,
            "ClusterView.xaml the size chips")

    # ---- the character chip and the class chips
    char_block = css_rule(sheets, ".m-atrium .a-char")
    char_name = re.search(r'<Label Text="\{Binding PickedCombo\.TopBuildText\}".*?/>', view_text, re.S)
    if char_name:
        match = re.search(r'FontSize="([\d.]+)"', char_name.group(0))
        compare("the character chip's name",
                scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-char b"), "font-size")),
                float(match.group(1)) if match else None,
                "ClusterView.xaml the character chip")
    char_border = re.search(r'<Border Padding="([^"]+)"[^>]*IsVisible="\{Binding HasPickedCombo\}"', view_text, re.S)
    if char_border:
        compare("the character chip's vertical padding",
                scaled_view_value((css_padding(char_block) or [None])[0]),
                xaml_padding(char_border.group(0))[0],
                "ClusterView.xaml the character chip")

    cls_block = css_rule(sheets, ".m-atrium .a-cls")
    cls_label = re.search(r'<Label Text="\{Binding Text\}".*?/>', view_text, re.S)
    if cls_label:
        match = re.search(r'FontSize="([\d.]+)"', cls_label.group(0))
        compare("the class chip's text",
                scaled_view_value(css_px(cls_block, "font-size")),
                float(match.group(1)) if match else None,
                "ClusterView.xaml the class chip")
    cls_border = re.search(r'<Border Padding="([^"]+)"[^>]*ToolTipProperties\.Text="\{Binding Tooltip\}"', view_text, re.S)
    if cls_border:
        paddings = xaml_padding(cls_border.group(0))
        css_pads = css_padding(cls_block)
        if paddings and css_pads:
            for index in range(min(len(paddings), len(css_pads))):
                compare(f"the class chip's padding[{index}]", css_pads[index] * VIEW_SCALE, paddings[index],
                        "ClusterView.xaml the class chip")
    portrait = re.search(r'WidthRequest="([\d.]+)" HeightRequest="([\d.]+)"[^>]*IsVisible="\{Binding HasImage\}"', view_text, re.S)
    if portrait:
        compare("the class portrait's size",
                scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-cls img"), "width")),
                float(portrait.group(1)),
                "ClusterView.xaml the class chip")


def _style_setter(text: str, key: str, prop: str) -> float | None:
    style = re.search(rf'<Style x:Key="{re.escape(key)}".*?</Style>', text, re.S)
    if not style:
        return None
    setter = re.search(rf'<Setter Property="{re.escape(prop)}" Value="([\d.]+)"', style.group(0))
    return float(setter.group(1)) if setter else None


def _effective_style_font_size(text: str, key: str, seen: set[str] | None = None) -> float | None:
    seen = seen or set()
    if key in seen:
        return None
    seen.add(key)
    style = re.search(rf'<Style x:Key="{re.escape(key)}"([^>]*)>(.*?)</Style>', text, re.S)
    if not style:
        return None
    setter = re.search(r'<Setter Property="FontSize" Value="([\d.]+)"', style.group(2))
    if setter:
        return float(setter.group(1))
    based = re.search(r'BasedOn="\{StaticResource\s+(\w+)\}', style.group(1))
    return _effective_style_font_size(text, based.group(1), seen) if based else None


def check_view_scale() -> None:
    """Each page-local text variant must be 15% above its effective Atrium base style."""
    theme = APP / "Themes" / "Atrium.xaml"
    if not theme.exists():
        return
    theme_text = theme.read_text(encoding="utf-8")
    for filename, prefix in (("ClusterView.xaml", "Cluster"),
                             ("PanelView.xaml", "Panel"),
                             ("WatchersEyeView.xaml", "Eye")):
        path = APP / "Views" / filename
        if not path.exists():
            continue
        text = path.read_text(encoding="utf-8")
        for style in re.finditer(r'<Style x:Key="(' + re.escape(prefix) + r'A\w+)"([^>]*)>(.*?)</Style>', text, re.S):
            key, attrs, body = style.group(1), style.group(2), style.group(3)
            local = re.search(r'<Setter Property="FontSize" Value="([\d.]+)"', body)
            based = re.search(r'BasedOn="\{StaticResource\s+(\w+)\}', attrs)
            if not local or not based:
                continue
            baseline = _effective_style_font_size(theme_text, based.group(1))
            if baseline is not None:
                expected = baseline * VIEW_SCALE
                actual = float(local.group(1))
                if abs(expected - actual) > 0.01:
                    fail(f"{filename}: style {key} sets {actual:g}px but {based.group(1)} at the "
                         f"15% page scale is {expected:g}px")


def check_economy_table_headers() -> None:
    """Economy column headings stay unboxed and line up with the Market, card, and spread rows."""
    path = APP / "Views" / "EconomyView.xaml"
    if not path.exists():
        return
    view_text = path.read_text(encoding="utf-8")
    if "Cross-Pair" in view_text or "CrossPair" in view_text:
        fail("EconomyView.xaml: retired Cross-Pair subtab or pane is still present")
    for relative in (
            "Services/EconomyAnalyzer.cs", "Services/EconomyService.cs",
            "Models/EconomyData.cs", "ViewModels/MainViewModel.Economy.cs"):
        source = (APP / relative).read_text(encoding="utf-8")
        if "Cross-Pair" in source or "CrossPair" in source:
            fail(f"{relative}: retired Cross-Pair analysis or binding is still present")
    root = ET.parse(path).getroot()
    parents = {child: parent for parent in root.iter() for child in parent}
    expected = {
        "VOLUME": ("10.35,5.75", "Auto,Auto,*,199.85,172.5", "9.2", "EconomyMarketRowTemplate"),
        "COST": ("10.35,5.75", "Auto,140,140,140,100,*,32.2", "9.2", "EconomyCardFlipTemplate"),
        "PAIR": ("11.5,5.75", "Auto,115,115,103.5,*", "13.8", "EconomyOpportunityTemplate"),
    }
    headers: dict[str, ET.Element] = {}
    for element in root.iter():
        if local_name(element.tag) != "Grid":
            continue
        labels = [child for child in element if local_name(child.tag) == "Label"]
        for title in expected:
            if any(label.get("Text") == title for label in labels):
                headers[title] = element

    for title, (padding, columns, spacing, row_template) in expected.items():
        grid = headers.get(title)
        if grid is None:
            fail(f"EconomyView.xaml: the {title} table heading is missing")
            continue
        parent = parents.get(grid)
        if parent is None or local_name(parent.tag) != "Grid":
            fail(f"EconomyView.xaml: the {title} heading is wrapped in a Border instead of sitting bare in the pane")
        if grid.get("Padding") != padding:
            fail(f"EconomyView.xaml: the {title} heading inset is {grid.get('Padding')!r}, expected {padding!r}")
        if grid.get("ColumnDefinitions") != columns or grid.get("ColumnSpacing") != spacing:
            fail(f"EconomyView.xaml: the {title} heading columns do not match their data row")
        if any(key in grid.attrib for key in ("Background", "BackgroundColor", "Stroke", "StrokeThickness")):
            fail(f"EconomyView.xaml: the {title} heading has a background or border")
        if parent is not None and any(local_name(sibling.tag) == "BoxView" for sibling in parent):
            fail(f"EconomyView.xaml: the {title} heading still has a divider border underneath it")
        for label in (child for child in grid if local_name(child.tag) == "Label"):
            if label.get("Style") != "{StaticResource EconomyATableHead}":
                fail(f"EconomyView.xaml: the {title} heading label is not using the centered table-head style")

        template = next((item for item in root.iter()
                         if local_name(item.tag) == "DataTemplate"
                         and item.get(XNS + "Key") == row_template), None)
        row_grid = next((item for item in template.iter()
                         if local_name(item.tag) == "Grid"
                         and item.get("ColumnDefinitions") == columns), None) if template is not None else None
        if row_grid is None or row_grid.get("ColumnSpacing") != spacing:
            fail(f"EconomyView.xaml: the {title} heading no longer shares the data row's columns")

    style = next((item for item in root.iter()
                  if local_name(item.tag) == "Style"
                  and item.get(XNS + "Key") == "EconomyATableHead"), None)
    setters = ({item.get("Property"): item.get("Value") for item in style}
               if style is not None else {})
    if setters.get("VerticalOptions") != "Center" or setters.get("VerticalTextAlignment") != "Center":
        fail("EconomyView.xaml: table-head labels are not vertically centered")

    # Each subtab sizes its own first column: Market fits its longest name, Divination Cards
    # fits each whole card line, and Spread fits each pair on one line. A shared width made
    # card rewards clip and spread pairs wrap. The Market tab keeps its ItemColumnWidth.
    first_column_bindings = {
        "VOLUME": ("ITEM", "EconomyColumnMetrics.ItemColumnWidth", "EconomyMarketRowTemplate",
                 "ColumnMetrics.ItemColumnWidth"),
        "COST": ("ITEM", "EconomyColumnMetrics.CardColumnWidth", "EconomyCardFlipTemplate",
                 "ColumnMetrics.CardColumnWidth"),
        "PAIR": ("PAIR", "EconomyColumnMetrics.SpreadColumnWidth", "EconomyOpportunityTemplate",
                 "ColumnMetrics.SpreadColumnWidth"),
    }
    for title, (item_label, header_binding, template_key, row_binding) in first_column_bindings.items():
        grid = headers.get(title)
        item_head = next((child for child in grid
                          if local_name(child.tag) == "Label"
                          and child.get("Text") == item_label), None) if grid is not None else None
        if item_head is None or item_head.get("WidthRequest") != "{Binding " + header_binding + "}":
            fail(f"EconomyView.xaml: the {title} heading does not use its own first-column width")
        row_template = next((item for item in root.iter()
                             if local_name(item.tag) == "DataTemplate"
                             and item.get(XNS + "Key") == template_key), None)
        if row_template is None or not any(
                element.get("WidthRequest") == "{Binding " + row_binding + "}"
                for element in row_template.iter()):
            fail(f"EconomyView.xaml: {template_key} does not use its own first-column width")
    market_row_template = next((item for item in root.iter()
                                if local_name(item.tag) == "DataTemplate"
                                and item.get(XNS + "Key") == "EconomyMarketRowTemplate"), None)
    if market_row_template is None or not any(
            element.get("WidthRequest") == "{Binding ColumnMetrics.TrendColumnWidth}"
            for element in market_row_template.iter()):
        fail("EconomyView.xaml: EconomyMarketRowTemplate does not use the measured trend column width")
    trend_percent = next((element for element in market_row_template.iter()
                          if local_name(element.tag) == "Label"
                          and element.get("Text") == "{Binding ChangeText}"), None) \
        if market_row_template is not None else None
    if trend_percent is None or trend_percent.get("HorizontalTextAlignment") != "Start":
        fail("EconomyView.xaml: the Market trend percent must start right after its sparkline")
    trend_row_grid = next((element for element in market_row_template.iter()
                           if local_name(element.tag) == "Grid"
                           and element.get("ColumnDefinitions", "").startswith("121.9,")), None) \
        if market_row_template is not None else None
    if trend_row_grid is None:
        fail("EconomyView.xaml: the Market trend row must start the measured percent text after the 121.9 sparkline")

    market_header = headers.get("VOLUME")
    if market_header is not None:
        market_labels = [child for child in market_header if local_name(child.tag) == "Label"]
        trend_head = next((label for label in market_labels
                           if label.get("Text") == "{Binding EconomyTrendHeader}"), None)
        if trend_head is None:
            fail("EconomyView.xaml: the Market trend heading no longer binds its history-aware label")
        elif trend_head.get("WidthRequest") != "{Binding EconomyColumnMetrics.TrendColumnWidth}":
            fail("EconomyView.xaml: the Market trend heading must use the measured trend column width")
        if not any(label.get("Text") == "VOLUME" and label.get("Grid.Column") == "4"
                   for label in market_labels):
            fail("EconomyView.xaml: the Market volume heading must be VOLUME in the final column")

        price_head = next((child for child in market_header
                           if local_name(child.tag) == "HorizontalStackLayout"
                           and child.get("Grid.Column") == "3"), None)
        currency_toggle = next((element for element in market_header.iter()
                                if local_name(element.tag) == "Border"
                                and element.get("AutomationId") == "EconomyMarketCurrencyToggle"), None)
        if price_head is None or price_head.get("Margin") != "20.7,0,0,0":
            fail("EconomyView.xaml: the Prices heading needs its left gap after the trend column")
        elif not any(local_name(child.tag) == "Label" and child.get("Text") == "PRICES"
                     for child in price_head):
            fail("EconomyView.xaml: the Market price column heading must say PRICES")
        elif currency_toggle is None or not any(
                element.get("BindableLayout.ItemsSource") == "{Binding EconomyMarketCurrencyPills}"
                and element.get("BindableLayout.ItemTemplate") == "{StaticResource EconomyCurrencyPill}"
                for element in currency_toggle.iter()):
            fail("EconomyView.xaml: the Market price switch must carry the icon-only currency options")
        market_template_for_gap = next((item for item in root.iter()
                                        if local_name(item.tag) == "DataTemplate"
                                        and item.get(XNS + "Key") == "EconomyMarketRowTemplate"), None)
        price_gap = next((element for element in market_template_for_gap.iter()
                          if element.get("Grid.Column") == "3"
                          and local_name(element.tag) == "HorizontalStackLayout"
                          and element.get("Margin") == "20.7,0,0,0"), None) if market_template_for_gap is not None else None
        if price_gap is None:
            fail("EconomyView.xaml: Market prices need the same left gap as the Divine/Chaos selector")

        card_header = headers.get("COST")
        if card_header is not None:
            card_labels = {child.get("Text") for child in card_header if local_name(child.tag) == "Label"}
            for title in ("ITEM", "COST", "REVENUE", "CONFIDENCE"):
                if title not in card_labels:
                    fail(f"EconomyView.xaml: the card table heading is missing {title}")
            for binding in ("{Binding CardProfitHeader}", "{Binding CardMarginHeader}"):
                if binding not in card_labels:
                    fail(f"EconomyView.xaml: the card table heading is missing {binding}")
        for pill_source in ("EconomyCardSortPills", "EconomySpreadSortPills"):
            if not any(element.get("BindableLayout.ItemsSource") == "{Binding " + pill_source + "}"
                       and element.get("BindableLayout.ItemTemplate") == "{StaticResource EconomySortPill}"
                       for element in root.iter()):
                fail(f"EconomyView.xaml: Flips subtabs must have a Market-style SORT row bound to {pill_source}")
        filter_panel = next((element for element in root.iter()
                             if local_name(element.tag) == "WrapPanel"
                             and element.get("BindableLayout.ItemsSource") == "{Binding EconomyRewardFilterPills}"), None)
        if filter_panel is None:
            fail("EconomyView.xaml: the card reward filter pills must use WrapPanel so they keep their full width")
        if any(element.get("AutomationId") == "EconomyCardCurrencyToggle" for element in root.iter()):
            fail("EconomyView.xaml: the card table must show both Divine and Chaos values, not a currency switch")
        card_template = next((item for item in root.iter()
                              if local_name(item.tag) == "DataTemplate"
                              and item.get(XNS + "Key") == "EconomyCardFlipTemplate"), None)
        card_bindings = {element.get("Text") for element in card_template.iter()
                         if local_name(element.tag) == "Label"} if card_template is not None else set()
        for binding in ("{Binding CostPrimaryText}", "{Binding CostSecondaryText}",
                        "{Binding RevenuePrimaryText}", "{Binding RevenueSecondaryText}",
                        "{Binding ProfitPrimaryText}", "{Binding ProfitSecondaryText}",
                        "{Binding MarginText}", "{Binding ConfidenceText}",
                        "{Binding BuyLine}", "{Binding RewardLine}"):
            if binding not in card_bindings:
                fail(f"EconomyView.xaml: the card rows are missing {binding}")

    # Hidden panes must leave the visual tree: a transparent overlay on WinUI still hit-tests its
    # children, so it swallows clicks and hover on the pane underneath.
    for pane_binding in ("IsMarketPaneActive", "FlipsPaneActive",
                         "IsDivinationCardsPaneActive", "IsSpreadPaneActive"):
        if not any(element.get("IsVisible") == "{Binding " + pane_binding + "}"
                   for element in root.iter()):
            fail(f"EconomyView.xaml: the {pane_binding} pane must switch with IsVisible so hidden panes never catch input")
    if any(element.get("InputTransparent") == "True" and element.get("Opacity") == "0"
           for element in root.iter()):
        fail("EconomyView.xaml: an invisible overlay pane is back — hidden panes must use IsVisible, not Opacity plus InputTransparent")

    market_vm = APP / "ViewModels" / "MainViewModel.Economy.cs"
    if market_vm.exists() and 'private string _economyTrendHeader = "24H TREND";' not in market_vm.read_text(encoding="utf-8"):
        fail("MainViewModel.Economy.cs: the default Market trend heading must be 24H TREND")

    market_collection = next((item for item in root.iter()
                              if local_name(item.tag) == "CollectionView"
                              and item.get("ItemsSource") == "{Binding EconomyMarketRows}"), None)
    if market_collection is None or market_collection.get("ItemSizingStrategy") != "MeasureFirstItem":
        fail("EconomyView.xaml: Market should size the shared row template once, not measure every item")

    market_template = next((item for item in root.iter()
                            if local_name(item.tag) == "DataTemplate"
                            and item.get(XNS + "Key") == "EconomyMarketRowTemplate"), None)
    if market_template is not None:
        market_labels = [item for item in market_template.iter() if local_name(item.tag) == "Label"]
        if not any(item.get("Text") == "{Binding SelectedPriceText}" for item in market_labels):
            fail("EconomyView.xaml: Market rows do not display their selected currency price")
        if any(item.get("Text") in ("{Binding DivineText}", "{Binding ChaosText}") for item in market_labels):
            fail("EconomyView.xaml: Market rows still show Divine and Chaos prices together")
        price_icon = next((item for item in market_template.iter()
                           if local_name(item.tag) == "CachedIcon"
                           and item.get("ImageUrl") == "{Binding SelectedPriceIcon}"
                           and item.get("IsVisible") == "{Binding HasSelectedPrice}"), None)
        if price_icon is None:
            fail("EconomyView.xaml: the selected price is missing its matching currency icon")
        stale_marker = next((item for item in market_template.iter()
                             if local_name(item.tag) == "Border"
                             and item.get("IsVisible") == "{Binding IsStalePrice}"
                             and any(local_name(child.tag) == "Label" and child.get("Text") == "STALE"
                                     for child in item.iter())), None)
        if stale_marker is None:
            fail("EconomyView.xaml: Market rows must mark a last known price with a STALE label")
        item_icon = next((item for item in market_template.iter()
                          if local_name(item.tag) == "CachedIcon"
                          and item.get("ImageUrl") == "{Binding Image}"), None)
        reveal_behavior = next((item for item in market_template.iter()
                                if local_name(item.tag) == "MarketRowImageRevealBehavior"), None)
        reveal_behavior_path = APP / "Behaviors" / "MarketRowImageRevealBehavior.cs"
        reveal_behavior_source = reveal_behavior_path.read_text(encoding="utf-8") \
            if reveal_behavior_path.exists() else ""
        if item_icon is None or reveal_behavior is None or \
                "FadeToAsync(_visibleOpacity" not in reveal_behavior_source or \
                "nameof(Image.IsLoading)" not in reveal_behavior_source or \
                "PixelWidth > 0" not in reveal_behavior_source or \
                "PixelHeight > 0" not in reveal_behavior_source:
            fail("EconomyView.xaml: Market rows must reveal only after their recycled item icon decodes")
        required_reveal = (
            "FadeDuration = 180", "RiseDuration = 260", "RiseOffset = 8",
            "RippleStepMilliseconds = 24", "MaxAnimatedRows = 8",
            "StartRevealAnimation", "if (!ShouldAnimateRow())",
            "DispatchDelayed(LoadFallbackDelay", "FromMilliseconds(2500)",
        )
        if any(check not in reveal_behavior_source for check in required_reveal):
            fail("MarketRowImageRevealBehavior.cs: bounded fade reveals or the decode fallback are missing")
        if any(token in reveal_behavior_source for token in (
                "row.Measure(", "new Animation(", "row.HeightRequest", "row.Margin",
                "row.Scale")):
            fail("MarketRowImageRevealBehavior.cs: reveals must not change row layout or create per-frame animation")
        market_row_source = (APP / "ViewModels" / "EconomyItems.cs").read_text(encoding="utf-8")
        market_vm_source = market_vm.read_text(encoding="utf-8") if market_vm.exists() else ""
        if "MarketListIndex" not in market_row_source or "SetMarketListIndex(index)" not in market_vm_source:
            fail("EconomyMarketRows must carry their sorted positions for the continuous ripple cadence")
        volume_label = next((item for item in market_labels
                             if item.get("Text") == "{Binding VolumeText}"), None)
        volume_icon = next((item for item in market_template.iter()
                            if local_name(item.tag) == "CachedIcon"
                            and item.get("ImageUrl") == "{Binding ChaosIcon}"
                            and item.get("IsVisible") == "{Binding HasVolume}"), None)
        if volume_label is None or volume_icon is None:
            fail("EconomyView.xaml: Market volume amounts must be followed by a visible Chaos Orb icon")
        elif volume_icon.get("WidthRequest") != "20.7" or volume_icon.get("HeightRequest") != "20.7":
            fail("EconomyView.xaml: the Market volume Chaos Orb icon must match the 20.7 price-row orb size")
        currency_pill = next((item for item in root.iter()
                              if local_name(item.tag) == "DataTemplate"
                              and item.get(XNS + "Key") == "EconomyCurrencyPill"), None)
        pill_icon = next((item for item in currency_pill.iter()
                          if local_name(item.tag) == "CachedIcon"), None) if currency_pill is not None else None
        if pill_icon is None or pill_icon.get("WidthRequest") != "20.7" or \
                pill_icon.get("HeightRequest") != "20.7":
            fail("EconomyView.xaml: the Prices switch orb icons must match the 20.7 price-row orb size")

        if "ShowImmediate" not in reveal_behavior_source:
            fail("MarketRowImageRevealBehavior.cs: rows outside the animated batch must show without per-row work")

    for template_key in ("EconomyMarketRowTemplate", "EconomyCardFlipTemplate", "EconomyOpportunityTemplate"):
        row_template = next((item for item in root.iter()
                             if local_name(item.tag) == "DataTemplate"
                             and item.get(XNS + "Key") == template_key), None)
        if row_template is None:
            continue
        row_hover = next((item for item in row_template.iter()
                          if local_name(item.tag) == "HoverBehavior"), None)
        if row_hover is None or any(key in row_hover.attrib
                                    for key in ("GlowKey", "RestingGlowKey", "LiftX", "LiftY")):
            fail(f"EconomyView.xaml: virtualized {template_key} rows must not animate DropShadows or lift on hover")


def check_economy_icon_cache() -> None:
    """Dynamic Economy icons must be backed by the app-managed persistent disk cache."""
    view_path = APP / "Views" / "EconomyView.xaml"
    if not view_path.exists():
        return

    try:
        root = ET.parse(view_path).getroot()
    except ET.ParseError:
        return

    expected_bindings = {
        "{Binding Icon}",
        "{Binding Image}",
        "{Binding SelectedPriceIcon}",
        "{Binding ChaosIcon}",
        "{Binding RewardImage}",
        "{Binding CostPrimaryIcon}",
        "{Binding CostSecondaryIcon}",
        "{Binding RevenuePrimaryIcon}",
        "{Binding RevenueSecondaryIcon}",
        "{Binding ProfitPrimaryIcon}",
        "{Binding ProfitSecondaryIcon}",
    }
    cached_icons = [element for element in root.iter() if local_name(element.tag) == "CachedIcon"]
    cached_bindings = {element.get("ImageUrl") for element in cached_icons}
    for binding in expected_bindings - cached_bindings:
        fail(f"EconomyView.xaml: {binding} is not loaded through the local icon cache")

    uncached_remote_bindings = [
        element.get("Source") for element in root.iter()
        if local_name(element.tag) == "Image" and element.get("Source") in expected_bindings
    ]
    if uncached_remote_bindings:
        fail("EconomyView.xaml: a dynamic Economy icon still binds directly to Image.Source")

    coverage_label = next((element for element in root.iter()
                           if local_name(element.tag) == "Label"
                           and element.get("AutomationId") == "EconomyIconCacheStatus"), None)
    if coverage_label is None or coverage_label.get("Text") != "{Binding EconomyIconCoverageText}" or \
            coverage_label.get("ToolTipProperties.Text") != "{Binding EconomyIconCoverageTooltip}":
        fail("EconomyView.xaml: the Economy header is missing its cached/missing icon count label")
    elif coverage_label.get("IsEnabled") != "{Binding HasMissingMarketIconRows}" or not any(
            local_name(element.tag) == "TapGestureRecognizer" and
            element.get("Command") == "{Binding ToggleMissingMarketIconListCommand}"
            for element in coverage_label.iter()):
        fail("EconomyView.xaml: the icon coverage label must open the missing-row list when names are available")

    missing_list = next((element for element in root.iter()
                         if local_name(element.tag) == "CollectionView"
                         and element.get("ItemsSource") == "{Binding EconomyMissingIconRows}"), None)
    if missing_list is None or not any(local_name(element.tag) == "Grid" and
                                       element.get("IsVisible") == "{Binding IsMissingMarketIconListVisible}"
                                       for element in root.iter()):
        fail("EconomyView.xaml: the missing Market icon names must have a visible list panel")
    elif not any(local_name(element.tag) == "TapGestureRecognizer" and
                 element.get("Command") == "{Binding CloseMissingMarketIconListCommand}"
                 for element in root.iter()):
        fail("EconomyView.xaml: the missing Market icon list must be dismissible")

    model_path = APP / "Models" / "EconomyData.cs"
    model = model_path.read_text(encoding="utf-8") if model_path.exists() else ""
    if "IReadOnlyList<string> MissingRowLabels" not in model:
        fail("EconomyData.cs: icon coverage must carry the labels of uncached Market rows")

    cache_path = APP / "Services" / "IconImageCache.cs"
    cache = cache_path.read_text(encoding="utf-8") if cache_path.exists() else ""
    required_cache = (
        "new StreamImageSource", "SHA256.HashData", "File.Move(temporaryPath, path, overwrite: true)",
        "GetOrAdd(key, candidate)", "IsTrustedIconUri", "MaxIconBytes = 2 * 1024 * 1024",
        "LogDiskHit", "LogDownloadStarted", "MarketCoverageChanged", "market-coverage", "ClearAppCacheAsync",
    )
    if any(check not in cache for check in required_cache):
        fail("IconImageCache.cs: durable URL-keyed, de-duplicated disk caching or cache diagnostics are missing")

    missing_row_requirements = (
        "var rowLabels = rows.Select(row =>", "row.Name", "row.Category", "row.Metadata",
        "var missingRowLabels = Enumerable.Range(0, rowUrls.Length)",
        "rowUrls[index] is { } url && !cachedUrls.Contains(url)",
        "MissingRowLabels = missingRowLabels",
    )
    if any(check not in cache for check in missing_row_requirements):
        fail("IconImageCache.cs: missing Market labels must map to rows with a supported URL absent from cache")

    control_path = APP / "Views" / "Controls" / "CachedIcon.cs"
    control = control_path.read_text(encoding="utf-8") if control_path.exists() else ""
    if "ImageUrlProperty" not in control or "CreateImageSource(uri)" not in control:
        fail("CachedIcon.cs: Economy Image controls are not routed through IconImageCache")

    reveal_path = APP / "Behaviors" / "MarketRowImageRevealBehavior.cs"
    reveal = reveal_path.read_text(encoding="utf-8") if reveal_path.exists() else ""
    if "image is CachedIcon cachedIcon" not in reveal or "return cachedIcon.ImageUrl;" not in reveal:
        fail("MarketRowImageRevealBehavior.cs: Market decode tracking must key cached icons by their URL")

    app_store_path = APP / "Models" / "AppStore.cs"
    app_store = app_store_path.read_text(encoding="utf-8") if app_store_path.exists() else ""
    if "IconCacheRoot" not in app_store or "IconCacheRoot })" not in app_store:
        fail("AppStore.cs: local icons are not stored with app data and included in Clear Cache")

    program_path = APP / "MauiProgram.cs"
    program = program_path.read_text(encoding="utf-8") if program_path.exists() else ""
    if "AddSingleton<IconImageCache>()" not in program:
        fail("MauiProgram.cs: IconImageCache is not registered for Economy images")

    economy_service_path = APP / "Services" / "EconomyService.cs"
    economy_service = economy_service_path.read_text(encoding="utf-8") if economy_service_path.exists() else ""
    if "_iconCache.ClearAppCacheAsync(_store.ClearCache" not in economy_service:
        fail("EconomyService.cs: clearing app cache can leave an icon download recreating files")

    market_vm_path = APP / "ViewModels" / "MainViewModel.Economy.cs"
    market_vm = market_vm_path.read_text(encoding="utf-8") if market_vm_path.exists() else ""
    coverage_requirements = (
        "_economy.TrackMarketIconCoverage(snapshot.Markets)", "EconomyIconCoverageText",
        "coverage.RowsCached", "coverage.RowsMissing", "coverage.RowsWithIcon", "coverage.MarketRows",
        "coverage.UniqueUrlsCached", "coverage.UniqueUrls", "not rendered-image counts",
    )
    if any(check not in market_vm for check in coverage_requirements):
        fail("MainViewModel.Economy.cs: the Economy header must distinguish row and unique-URL cache-file counts")

    missing_row_view_model_requirements = (
        "EconomyMissingIconRows", "EconomyMissingIconRows.Clear()",
        "coverage.MissingRowLabels", "foreach (var missingRow in coverage.MissingRowLabels)",
        "HasMissingMarketIconRows", "ToggleMissingMarketIconList", "CloseMissingMarketIconList",
        " · VIEW", "Click VIEW to list missing rows.",
    )
    if any(check not in market_vm for check in missing_row_view_model_requirements):
        fail("MainViewModel.Economy.cs: missing icon names must reach the visible list and its commands")


def check_economy_league_picker() -> None:
    """The league picker must remain a visible, hit-testable native Windows Picker."""
    path = APP / "Views" / "SettingsView.xaml"
    if not path.exists():
        return

    root = ET.parse(path).getroot()
    parents = {child: parent for parent in root.iter() for child in parent}
    picker = next((element for element in root.iter()
                   if local_name(element.tag) == "Picker"
                   and element.get("AutomationId") == "EconomyLeaguePicker"), None)
    if picker is None:
        fail("SettingsView.xaml: the Economy league Picker is missing")
        return

    if picker.get("Opacity") in ("0", "0.0") or picker.get("InputTransparent") == "True" or picker.get("IsEnabled") == "False":
        fail("SettingsView.xaml: the native Economy league Picker is hidden or cannot receive input")
    if picker.get("ItemsSource") != "{Binding EconomyLeagueOptions}" or \
            picker.get("SelectedItem") != "{Binding SelectedEconomyLeague, Mode=TwoWay}" or \
            picker.get("ItemDisplayBinding") != "{Binding DisplayName}":
        fail("SettingsView.xaml: the Economy league Picker is missing its options or two-way selection binding")
    if "Title" in picker.attrib:
        fail("SettingsView.xaml: leave Picker.Title unset; WinUI renders it above the selected league value")

    parent = parents.get(picker)
    if parent is None or local_name(parent.tag) != "Border" or \
            parent.get("Style") != "{StaticResource ASegGroup}":
        fail("SettingsView.xaml: the visible Economy league Picker must sit inside its rounded segment surface")


def check_class_chips() -> None:
    """The row under the skill title is one chip per class, each with its share in the hover.

    It used to be a single pill fed by one class string and one portrait. With the top class
    missing its art the pill rendered empty — a blank circle in a rounded box — and the classes
    behind it were simply absent. The study draws up to three chips, each labelled with its class
    and each explaining itself on hover ("Slayer · 34% of this skill's builds"), and this rule
    keeps the app on that shape.
    """
    view = APP / "Views" / "ClusterView.xaml"
    if not view.exists():
        return

    text = view.read_text(encoding="utf-8")

    for legacy in ("SelectedSkillClasses", "SelectedSkillClassImage", "HasSelectedSkillClassImage"):
        if legacy in text:
            fail(f"ClusterView.xaml: binds '{legacy}' — the title row is one chip per class "
                 f"(SelectedSkillClassChips), not one pill made from the top class")

    if 'BindableLayout.ItemsSource="{Binding SelectedSkillClassChips}"' not in text:
        fail("ClusterView.xaml: the title row no longer repeats over SelectedSkillClassChips, so "
             "only one class can ever appear beside the skill")

    if 'ToolTipProperties.Text="{Binding Tooltip}"' not in text:
        fail("ClusterView.xaml: the class chip lost its hover — the study's chip explains its "
             "share there ('Juggernaut · 66% of this skill's builds')")

    # a chip with no portrait must still print its class: the label is not conditional
    for label in re.finditer(r'<Label Text="\{Binding Text\}"[^>]*>', text):
        if "IsVisible" in label.group(0):
            fail("ClusterView.xaml: the class chip's name is hidden when the portrait is missing — "
                 "that is the empty pill again; keep the name, hide only the image")

    items = APP / "ViewModels" / "DisplayItems.cs"
    if items.exists() and "of this skill's builds" not in items.read_text(encoding="utf-8"):
        fail("DisplayItems.cs: SkillClassChip no longer says \"of this skill's builds\" in its "
             "tooltip, so the percentage reads as a share of something unnamed")

    study = ROOT / "preview" / "atrium.js"
    if study.exists():
        script = study.read_text(encoding="utf-8")
        if "(skill.classes || []).slice(0, 3)" not in script:
            fail("preview/atrium.js: the preview stopped capping the class chips at three, so the "
                 "app and the study no longer draw the same row")



def check_notable_rows() -> None:
    """The notables ranking is one line per notable, and its last column is a share.

    The app put "Dagger pool · weight 240" where the study puts "12%", in a 40px column: every row
    was clipped mid-word and the ranking read as a column of stumps ("Dagger", "Armou", "Elemer").
    The study's baseline numbers are the measurement — 54px for the bar, 36px for the figure, 8px
    between — and the cluster inspector applies the 15% page scale to all three. This compares the
    row against that scaled baseline and refuses to let the sentence come back into a column that
    cannot hold it. The sentence belongs on the row's tooltip.
    """
    sheets = [ROOT / "preview" / "designs" / "designs.css", ROOT / "preview" / "atrium.css"]
    view = APP / "Views" / "PanelView.xaml"
    if not view.exists():
        return

    block = css_rule(sheets, ".m-atrium .a-notrow")
    if not block:
        return
    columns = re.search(r"grid-template-columns:\s*([^;]+);", block)
    gap = css_px(block, "gap")
    study = [float(v) for v in re.findall(r"([\d.]+)px", columns.group(1))] if columns else []

    text = view.read_text(encoding="utf-8")
    start = text.find('BindableLayout.ItemsSource="{Binding TopNotables}"')
    if start < 0:
        fail("PanelView.xaml: the notables ranking is gone — nothing binds TopNotables")
        return
    end = text.find("</VerticalStackLayout>", start)
    section = text[start:end if end > 0 else len(text)]
    line = text[:start].count("\n") + 1

    # The row may be hoisted into a shared DataTemplate so both rankings draw the same one; follow the
    # key the list names rather than insisting the markup sits inline.
    shared = re.search(r'BindableLayout\.ItemTemplate="\{StaticResource (\w+)\}"', section)
    if shared:
        opener = f'<DataTemplate x:Key="{shared.group(1)}">'
        template_start = text.find(opener)
        if template_start < 0:
            fail(f"PanelView.xaml:{line}: the ranking names the row template {shared.group(1)} but "
                 f"nothing defines it")
            return
        template_end = text.find("</DataTemplate>", template_start)
        section = text[template_start:template_end]
        line = text[:template_start].count("\n") + 1
    else:
        fail(f"PanelView.xaml:{line}: the ranking draws its row inline, so the second notables card "
             f"would have to copy it — share one DataTemplate")

    row = re.search(r"<Grid ColumnDefinitions=\"([^\"]+)\"(?: ColumnSpacing=\"([\d.]+)\")?[^>]*>", section)
    if not row:
        fail(f"PanelView.xaml:{line}: the notables row is no longer a Grid with stated columns")
        return

    actual = [part.strip() for part in row.group(1).split(",")]
    if len(studied := [actual[0]] + actual[1:]) == len(study) + 1:
        # the name column is the star; the two fixed ones are the study's bar and figure
        for baseline, got, what in zip(study, actual[1:], ("the bar", "the figure")):
            expected = baseline * VIEW_SCALE
            if abs(expected - float(got.rstrip("px"))) > 0.01:
                fail(f"PanelView.xaml:{line}: {what} is {got} but the scaled `.a-notrow` baseline is "
                     f"{expected:g}px")
    else:
        fail(f"PanelView.xaml:{line}: the notables row states {row.group(1)!r}; the study draws "
             f"a name, a bar and a figure")

    if gap is not None:
        stated = float(row.group(2)) if row.group(2) else 0.0
        expected_gap = gap * VIEW_SCALE
        if abs(expected_gap - stated) > 0.01:
            fail(f"PanelView.xaml:{line}: the notables row spaces its columns {stated:g}px apart, "
                 f"the scaled study gap is {expected_gap:g}px")

    # the figure at the end has to be a figure: a sentence in that column is what overflowed
    tail = re.search(r'<Label Grid.Column="2"[^>]*Text="\{Binding (\w+)\}', section)
    if not tail:
        fail(f"PanelView.xaml:{line}: the notables row has no label in its last column")
    elif tail.group(1) != "ValueText":
        fail(f"PanelView.xaml:{line}: the notables row prints {tail.group(1)} in the final share column — "
             f"that column holds ValueText; the sentence belongs on the tooltip")

    if 'ToolTipProperties.Text="{Binding DetailText}"' not in section:
        fail(f"PanelView.xaml:{line}: the notables row carries no DetailText tooltip, so the pool "
             f"and weight it no longer prints are not reachable at all")



def check_cards() -> None:
    """The combination card keeps the study's 10% baseline and adds the selected view's 15% scale.

    The global styles still match the study; ClusterView wraps their art, type, padding and row geometry
    in page-local variants. This checks the resulting view sizes, including that the art frame and the
    picture inside it grow together rather than clipping the picture.
    """
    sheets = [ROOT / "preview" / "designs" / "designs.css", ROOT / "preview" / "atrium.css"]
    theme = APP / "Themes" / "Atrium.xaml"
    view = APP / "Views" / "ClusterView.xaml"
    if not theme.exists() or not view.exists():
        return

    theme_text = theme.read_text(encoding="utf-8")
    view_text = view.read_text(encoding="utf-8")

    def compare(name: str, css_value: float | None, xaml_value: float | None, where: str) -> None:
        if css_value is None or xaml_value is None:
            return
        if abs(css_value - xaml_value) > 0.01:
            fail(f"{where}: {name} is {xaml_value:g} but the study's stylesheet says {css_value:g}")

    compare("the card art's size",
            css_px(css_rule(sheets, ".m-atrium .a-cardart"), "width"),
            _style_setter(theme_text, "ACardArt", "WidthRequest"),
            "Themes/Atrium.xaml ACardArt")
    compare("the card title's size",
            css_px(css_rule(sheets, ".m-atrium .a-cardbody b"), "font-size"),
            _style_setter(theme_text, "ACardTitle", "FontSize"),
            "Themes/Atrium.xaml ACardTitle")
    compare("the card share's size",
            css_px(css_rule(sheets, ".m-atrium .a-cardpct"), "font-size"),
            _style_setter(theme_text, "APct", "FontSize"),
            "Themes/Atrium.xaml APct")

    for style, selector in (("ANotable", ".m-atrium .a-cardbody .fx-notable"),
                            ("AMod", ".m-atrium .a-cardbody .fx-mod"),
                            ("AGear", ".m-atrium .a-cardbody .fx-gear")):
        compare(f"{style}'s size",
                css_px(css_rule(sheets, selector), "font-size"),
                _style_setter(theme_text, style, "FontSize"),
                f"Themes/Atrium.xaml {style}")

    card = re.search(r'<Style x:Key="ACard".*?</Style>', theme_text, re.S)
    if card:
        css_card = css_rule(sheets, ".m-atrium .a-card")
        css_pads = css_padding(css_card)
        pads = xaml_padding(card.group(0))
        if css_pads and pads:
            for index in range(min(len(css_pads), len(pads))):
                compare(f"the card's padding[{index}]", css_pads[index], pads[index],
                        "Themes/Atrium.xaml ACard")
        radius = re.search(r'CornerRadius="([\d.]+)"', card.group(0))
        compare("the card's corner radius",
                css_px(css_card, "border-radius"),
                float(radius.group(1)) if radius else None,
                "Themes/Atrium.xaml ACard")

    # The art column and the image inside it have to grow together: a fixed frame around a bigger
    # picture is a clipped picture. The card's own row is the only Grid whose columns are a stated art
    # width, a star and an Auto, and the first Border after it is the art frame (the title's gem sits
    # above the row).
    grid = re.search(r'<Grid ColumnDefinitions="([\d.]+),\*,Auto" ColumnSpacing="([\d.]+)">', view_text)
    css_cols = re.search(r"grid-template-columns:\s*([^;]+);", css_rule(sheets, ".m-atrium .a-card"))
    if css_cols and grid:
        art = re.search(r"([\d.]+)px", css_cols.group(1))
        compare("the card's art column", scaled_view_value(float(art.group(1)) if art else None),
                float(grid.group(1)), "ClusterView.xaml the combination card")
        compare("the card's column gap",
                scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-card"), "gap")),
                float(grid.group(2)), "ClusterView.xaml the combination card")
    frame = re.search(r'<Border WidthRequest="([\d.]+)" HeightRequest="([\d.]+)" Padding="([\d.]+)"[^>]*>\s*<Border.StrokeShape>\s*<RoundRectangle CornerRadius="([\d.]+)"',
                      view_text[grid.end():], re.S) if grid else None
    if frame:
        compare("the frame around the card art",
                scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-cardart"), "width")),
                float(frame.group(1)), "ClusterView.xaml the combination card")
        compare("the frame's corner radius",
                scaled_view_value(css_px(css_rule(sheets, ".m-atrium .a-cardart"), "border-radius")),
                float(frame.group(4)), "ClusterView.xaml the combination card")
    else:
        fail("ClusterView.xaml: the combination card's art frame is no longer a sized Border — the "
             "image inside it would size itself and the card row would jump")



# ------------------------------------------------------------------ hover text colours

STYLE_BLOCK = re.compile(r'<Style\s+x:Key="(\w+)"([^>]*)>(.*?)</Style>', re.S)
# a paired <Label ...>...</Label> and not a self-closing <Label ... />, which has no body to search
LABEL_BLOCK = re.compile(r'<Label\b(?![^>]*/>)([^>]*)>(.*?)</Label>', re.S)


def _dynamic_key(value: str | None) -> str | None:
    """The key inside {DynamicResource X}, or None for a literal colour."""
    if not value:
        return None
    match = re.fullmatch(r"\{DynamicResource\s+(\w+)\}", value.strip())
    return match.group(1) if match else None


def _label_styles() -> dict[str, tuple[str, str]]:
    """Style key -> (BasedOn key, the palette key its TextColor comes from)."""
    styles: dict[str, tuple[str, str]] = {}
    for path in sorted((APP / "Themes").glob("*.xaml")):
        text = path.read_text(encoding="utf-8")
        for match in STYLE_BLOCK.finditer(text):
            key, attrs, body = match.group(1), match.group(2), match.group(3)
            if 'TargetType="Label"' not in attrs:
                continue
            based = re.search(r'BasedOn="\{StaticResource\s+(\w+)\}', attrs)
            colour = re.search(r'Property="TextColor"\s+Value="\{DynamicResource\s+(\w+)\}', body)
            styles[key] = (based.group(1) if based else "", colour.group(1) if colour else "")
    return styles


def _own_text_key(attrs: str, styles: dict[str, tuple[str, str]]) -> str | None:
    """The palette key a Label's text colour comes from: inline first, then its style chain."""
    inline = re.search(r'TextColor="([^"]+)"', attrs)
    if inline:
        key = _dynamic_key(inline.group(1))
        if key:
            return key
    style = re.search(r'Style="\{StaticResource\s+(\w+)\}', attrs)
    if not style:
        return None
    key, seen = style.group(1), set()
    while key and key not in seen:
        seen.add(key)
        based, colour = styles.get(key, ("", ""))
        if colour:
            return colour
        key = based
    return None


def check_hover_text() -> None:
    """A label that brightens under the pointer has to come back to the colour it wears.

    The restore was written as a guessed key rather than the label's own, so the two figures that
    matter most in the panel — the notables ranking's share and the crafting card's target — came back
    as AccentSoft after one hover and stayed white for the rest of the session. The study never does
    this: `.a-notrow:hover b` brightens to the text colour and `.a-notrow b` is the same accent-soft
    underneath. Anything with a HoverBehavior therefore has to rest on the key its own style or its
    own attribute already names, and this says so by file and line.
    """
    styles = _label_styles()
    for path in sorted(APP.rglob("*.xaml")):
        text = path.read_text(encoding="utf-8")
        for label in LABEL_BLOCK.finditer(text):
            attrs, body = label.group(1), label.group(2)
            hover = re.search(r'<behaviors:HoverBehavior\b([^>]*)/>', body)
            if not hover or 'TextKey=' not in hover.group(1):
                continue
            own = _own_text_key(attrs, styles)
            if own is None:
                continue  # a literal colour or an unknown style: nothing to compare against
            resting = re.search(r'RestingTextKey="(\w+)"', hover.group(1))
            if not resting:
                row = text[:label.start()].count("\n") + 1
                fail(f"{path.relative_to(ROOT)}:{row}: the label brightens under the pointer but states "
                     f"no RestingTextKey, so it never comes back to {own}")
                continue
            if resting.group(1) != own:
                row = text[:label.start()].count("\n") + 1
                fail(f"{path.relative_to(ROOT)}:{row}: the label wears {own} and rests on "
                     f"{resting.group(1)} — after one hover it never returns to its own colour")


def check_market_volume_bar() -> None:
    """Market volume bars use the selected category's stable scale and fill the actual track."""
    model_path = APP / "ViewModels" / "EconomyItems.cs"
    view_model_path = APP / "ViewModels" / "MainViewModel.Economy.cs"
    view_path = APP / "Views" / "EconomyView.xaml"
    model = model_path.read_text(encoding="utf-8")
    view_model = view_model_path.read_text(encoding="utf-8")
    view = view_path.read_text(encoding="utf-8")

    if "public double VolumeBarScale => VolumeBarPercent / 100d;" not in model:
        fail("EconomyItems.cs: Market volume percent must map to a 0-1 scale for the full-width bar")
    if "Math.Clamp(volume / maxVolume * 100, 0, 100)" not in model or "volume > 0" not in model:
        fail("EconomyItems.cs: empty or invalid Market volumes must produce an empty bar")

    start = view_model.find("private void ApplyMarketFilter()")
    end = view_model.find("private void ApplyCardFilter()", start)
    block = view_model[start:end] if start >= 0 and end > start else ""
    category_at = block.find("categoryRows.Where(item => CategoryMatches(SelectedEconomyCategory, item.Category))")
    materialize_at = block.find("var categoryScaleRows = categoryRows.ToArray();")
    maximum_at = block.find("categoryScaleRows\n            .Select(item => item.Point.VolumeChaosPerHour)")
    search_at = block.find("var search = MarketSearchText.Trim();")
    set_scale_at = block.find("item.SetVolumeScale(maxVolume);")
    if not (0 <= category_at < materialize_at < maximum_at < search_at and set_scale_at > maximum_at):
        fail("MainViewModel.Economy.cs: volume bars must scale to the selected category before search filtering")

    try:
        tree = ET.parse(view_path)
        bars = [element for element in tree.iter()
                if local_name(element.tag) == "Border" and
                element.get("ScaleX") == "{Binding VolumeBarScale}"]
    except ET.ParseError:
        bars = []
    if not any(bar.get("AnchorX") == "0" and bar.get("HorizontalOptions") == "Fill" for bar in bars):
        fail("EconomyView.xaml: the volume fill must scale from the left edge across the real track")
    if 'WidthRequest="{Binding VolumeBarPercent, Converter={StaticResource PercentWidth}' in view:
        fail("EconomyView.xaml: the Market volume bar still has a fixed-width cap")


def _right_thickness(value: str | None) -> float:
    if not value:
        return 0.0
    try:
        parts = [float(part.strip()) for part in value.split(",")]
    except ValueError:
        return 0.0
    if len(parts) == 1:
        return parts[0]
    if len(parts) == 2:
        return parts[1]
    if len(parts) == 4:
        return parts[2]
    return 0.0


def check_hover_lift_bounds() -> None:
    """The 2.3px rightward hover shift must fit inside its parent's right gutter.

    v1.098 removed the shift to stop the crop; that removed a wanted interaction. Keep the shift
    on the pill, row and combo-card controls and require a right gutter on every clipping parent.
    """
    max_lift = 2.3
    for path in sorted(APP.rglob("*.xaml")):
        try:
            root = ET.parse(path).getroot()
        except ET.ParseError:
            continue
        for element in root.iter():
            if local_name(element.tag) != "HoverBehavior":
                continue
            lift = element.get("LiftX")
            if lift is None:
                continue
            try:
                value = float(lift)
            except ValueError:
                value = max_lift + 1
            if value < 0 or value > max_lift + 1e-6:
                fail(f"{path.name}: HoverBehavior LiftX must stay between 0 and {max_lift:g}px so the shift fits its right gutter")

    def template_hover_lift(root: ET.Element, key: str) -> float:
        template = next((item for item in root.iter()
                         if local_name(item.tag) == "DataTemplate"
                         and item.get(XNS + "Key") == key), None)
        hover = next((item for item in template.iter()
                      if local_name(item.tag) == "HoverBehavior"), None) if template is not None else None
        if hover is None:
            fail(f"{key}: missing HoverBehavior; the 2.3px hover shift was removed")
            return 0.0
        try:
            return float(hover.get("LiftX", "0"))
        except ValueError:
            return 0.0

    def require_lift(label: str, value: float) -> None:
        if abs(value - max_lift) > 1e-6:
            fail(f"{label}: HoverBehavior LiftX must stay at {max_lift:g}px, not {value:g}")

    def require_gutter(label: str, value: float, lift: float) -> None:
        if value + 1e-6 < lift:
            fail(f"{label}: right-side gutter {value:g}px is smaller than the {lift:g}px hover shift; the control will be cropped")

    economy_path = APP / "Views" / "EconomyView.xaml"
    try:
        economy_root = ET.parse(economy_path).getroot()
    except ET.ParseError:
        economy_root = None
    if economy_root is not None:
        sort_lift = template_hover_lift(economy_root, "EconomySortPill")
        require_lift("EconomyView.xaml: EconomySortPill", sort_lift)
        sort_border = next((item for item in economy_root.iter()
                            if local_name(item.tag) == "DataTemplate"
                            and item.get(XNS + "Key") == "EconomySortPill"), None)
        sort_border = next((item for item in sort_border.iter()
                            if local_name(item.tag) == "Border"), None) if sort_border is not None else None
        require_gutter("EconomyView.xaml: EconomySortPill margin",
                       _right_thickness(sort_border.get("Margin") if sort_border is not None else None), sort_lift)

        # FlexLayout ignored the pill's right margin for its own bounds, so the 2.3px hover shift
        # crossed the FlexLayout edge and was cropped. Host the pills in a stack layout whose
        # owner carries the right gutter as padding inside its own bounds.
        parents = {child: parent for parent in economy_root.iter() for child in parent}
        for binding in ("{Binding EconomySortPills}", "{Binding EconomyCardSortPills}",
                        "{Binding EconomySpreadSortPills}"):
            host = next((item for item in economy_root.iter()
                         if item.get("BindableLayout.ItemsSource") == binding), None)
            if host is None:
                fail(f"EconomyView.xaml: no pill host for {binding}")
                continue
            if local_name(host.tag) == "FlexLayout":
                fail(f"EconomyView.xaml: {binding} is hosted in FlexLayout; its right gutter is cropped on hover")
            owner = parents.get(host)
            gutter = 0.0
            for _ in range(3):
                if owner is None:
                    break
                gutter += (_right_thickness(owner.get("Padding")) + _right_thickness(owner.get("Margin")))
                if gutter >= sort_lift:
                    break
                owner = parents.get(owner)
            require_gutter(f"EconomyView.xaml: {binding} host gutter", gutter, sort_lift)

        filter_lift = template_hover_lift(economy_root, "EconomyFilterPill")
        require_lift("EconomyView.xaml: EconomyFilterPill", filter_lift)
        filter_host = next((item for item in economy_root.iter()
                            if item.get("BindableLayout.ItemsSource") == "{Binding EconomyRewardFilterPills}"), None)
        require_gutter("EconomyView.xaml: reward filter WrapPanel padding",
                       _right_thickness(filter_host.get("Padding") if filter_host is not None else None), filter_lift)

        category_lift = template_hover_lift(economy_root, "EconomyCategoryRow")
        require_lift("EconomyView.xaml: EconomyCategoryRow", category_lift)
        category_host = next((item for item in economy_root.iter()
                              if item.get("BindableLayout.ItemsSource") == "{Binding EconomyCategories}"), None)
        require_gutter("EconomyView.xaml: category list padding",
                       _right_thickness(category_host.get("Padding") if category_host is not None else None), category_lift)

    for view_name, binding, label in (
        ("ClusterView.xaml", "{Binding Combos}", "ClusterView.xaml: combo list padding"),
        ("WatchersEyeView.xaml", "{Binding EyeCombos}", "WatchersEyeView.xaml: eye combo list padding"),
    ):
        view_path = APP / "Views" / view_name
        try:
            view_root = ET.parse(view_path).getroot()
        except ET.ParseError:
            continue
        lifts = []
        for element in view_root.iter():
            if local_name(element.tag) != "HoverBehavior":
                continue
            try:
                lifts.append(float(element.get("LiftX", "0")))
            except ValueError:
                pass
        positive = [value for value in lifts if value > 0]
        if not positive:
            fail(f"{view_name}: combo card hover shift was removed; restore LiftX=2.3")
            continue
        require_lift(f"{view_name}: combo card", max(positive))
        host = next((item for item in view_root.iter()
                     if item.get("BindableLayout.ItemsSource") == binding), None)
        require_gutter(label, _right_thickness(host.get("Padding") if host is not None else None), max(positive))


def main() -> int:
    global BRUSHES
    properties, commands = collect_csharp_symbols()
    BRUSHES = collect_gradient_keys()
    keys = collect_resources() | collect_theme_keys()

    for path in sorted(APP.rglob("*.xaml")):
        check_file(path, keys, properties, commands)

    check_code_behind()
    check_fonts()
    check_plates()
    check_style_setters()
    check_button_corner_radii()
    check_style_targets()
    check_view_scale()
    check_economy_table_headers()
    check_economy_icon_cache()
    check_economy_league_picker()
    check_class_chips()
    check_header_chips()
    check_notable_rows()
    check_cards()
    check_market_volume_bar()
    check_hover_text()
    check_hover_lift_bounds()
    check_custom_prefixes(properties, commands, keys)

    print(f"resources: {len(keys)}   properties: {len(properties)}   commands: {len(commands)}")
    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print("XAML checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
