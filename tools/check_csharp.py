#!/usr/bin/env python3
"""Syntax-check every C# file in the repo with tree-sitter.

The sandbox has no .NET SDK (and MAUI cannot build on Linux anyway), so this is the
closest thing to a compiler pass: it parses each file with the official C# grammar and
reports syntax errors plus unresolved `using` namespaces that don't exist in the tree.

It also catches the mistakes the grammar happily accepts and the compiler rejects: `new[] { }`
(CS0826, nothing to infer the element type from), nullable annotations in an auto-generated file
without a `#nullable` context (CS8669), and - the one that keeps reaching real builds - an object
initializer that names a member its type no longer has (CS0117), which is what deleting a property
leaves behind.
"""
from __future__ import annotations

import re
import subprocess
import sys
from pathlib import Path

import tree_sitter_c_sharp
from tree_sitter import Language, Parser

ROOT = Path(__file__).resolve().parents[1]
LANGUAGE = Language(tree_sitter_c_sharp.language())


def walk(node):
    stack = [node]
    while stack:
        current = stack.pop()
        yield current
        stack.extend(current.children)


# Types that were deleted with the scraping pipeline. The C# compiler reports a reference to one as
# CS0246, but nothing before this check did: `_ladderItems` kept `IReadOnlyList<BuildItem>` alive for a
# whole build of the tree after BuildItem itself was gone, and the only thing that caught it was a human
# reading the IDE's error list. A name here may not be mentioned anywhere in the source, comments
# included - the deletion is the point.
RETIRED_TYPES: list[str] = [
    "BuildItem",
    "BuildsPageScraper",
    "CharacterPageScraper",
    "CharacterJsonParser",
    "ClusterJewelParser",
    "DictionaryDecoder",
    "DpsParser",
    "IPageReader",
    "JsText",
    "NotablesPageScraper",
    "PoeNinjaClient",
    "ProtoWire",
    "RateLimitedException",
    "RequestPacer",
    "SearchResponse",
    "SnapshotStore",
    "SyncService",
    "WatcherEyeParser",
    # the removed view models and shells of the same era
    "BrowserPageReader",
    "EyeCensusCommand",
    "LadderItems",
    "SyncCommand",
]

# API landmines: calls that parse cleanly, look plausible, and are rejected (or obsoleted) by
# .NET 10 MAUI. Each cost a real build round trip on the Windows machine this cannot build on.
LANDMINES: list[tuple[str, str]] = [
    (r"\.(FadeTo|TranslateTo|ScaleTo|RotateTo|RelScaleTo|LayoutTo)\s*\(",
     "the animation extensions were renamed in .NET 10 — use FadeToAsync/TranslateToAsync/... (CS0618)"),
    (r"MergedDictionaries\b[^;]*\.Insert\s*\(",
     "MergedDictionaries is an ICollection — Insert() does not exist, use Add() (CS1501)"),
    (r"\bDisplayAlert\s*\(", "DisplayAlert was renamed in .NET 10 — use DisplayAlertAsync (CS0618)"),
    (r"\bDisplayActionSheet\s*\(", "DisplayActionSheet was renamed in .NET 10 — use DisplayActionSheetAsync (CS0618)"),
    (r"\.Shadow\s*=\s*null\s*;",
     "VisualElement.Shadow is annotated non-null — restore the shadow that was saved (CS8625)"),
    (r"\bContent\s*=\s*null\s*;",
     "ContentView.Content is annotated non-null — use null! and say why (CS8625)"),
    (r"\bApplication\.Current\.MainPage\b", "Application.MainPage is obsolete — resolve the window's page (CS0618)"),
    (r"\bMicrosoft\.UI\.Xaml\.Media\.AcrylicBackgroundSource\b",
     "WinUI AcrylicBrush has no AcrylicBackgroundSource type; omit the unsupported BackgroundSource initializer (CS0234)"),
]


TYPE_NODES = {"class_declaration", "record_declaration", "struct_declaration", "interface_declaration"}


def type_name(node):
    name = node.child_by_field_name("name")
    return name.text.decode("utf-8") if name is not None else None


INTERPOLATION_HOLE = re.compile(r"\{\{(?P<expression>[^{}]*)\}\}")
RAW_STRING = re.compile(r'(?P<dollars>\$*)(?P<quotes>""")', re.M)
IDENTIFIER = re.compile(r"[A-Za-z_]\w*")

# words that are in scope in every method, and so are never a missing declaration
HOLE_WORDS = {
    "true", "false", "null", "this", "base", "nameof", "typeof", "default", "new", "string", "int",
    "long", "double", "float", "decimal", "bool", "byte", "char", "var", "is", "as", "out", "ref",
    "Math", "String", "JsonSerializer", "string.Empty",
}


def raw_string_spans(text: str) -> list[tuple[int, int, int]]:
    """Every interpolated raw string literal: (start, end, dollars).

    A raw literal opens with N dollars and three quotes; a literal with N dollars interpolates on N
    braces, so a four-dollar ``$$`` literal is the one whose holes are double-braced - the shape this
    app's browser scripts use.
    """
    spans: list[tuple[int, int, int]] = []
    position = 0
    while True:
        opening = RAW_STRING.search(text, position)
        if opening is None:
            break
        dollars = len(opening.group("dollars"))
        start = opening.end()
        closing = text.find('"""', start)
        if closing < 0:
            break
        spans.append((start, closing, dollars))
        # keep landing, not closing: the same literal cannot open another one
        position = closing + 3
    return spans


CALLABLES = {
    "method_declaration",
    "constructor_declaration",
    "destructor_declaration",
    "local_function_statement",
    "operator_declaration",
}


def parameter_leaks(sources: dict[str, str]) -> list[str]:
    """A parameter of one method used inside another, which never received it.

    CS0103, and it reads as nonsense: `minRows` and `rails` were added to ReadAsync, passed to the
    page-settling method it calls, and the compiler reported them as names that do not exist in the
    current context - because that method's signature had not been given them. A local of the wrong
    method is a name that exists *somewhere* in the file, which is why no grep-shaped check found it
    and why this one works from the syntax tree.
    """
    problems: list[str] = []

    for path, text in sources.items():
        tree = Parser(LANGUAGE).parse(text.encode("utf-8"))

        # every parameter name in the file, so a name that belongs to some other method is known
        parameters: dict[str, int] = {}
        members: set[str] = set()

        for node in walk(tree.root_node):
            if node.type in CALLABLES:
                parameters.update(_parameter_names(node))
            if node.type in ("field_declaration", "property_declaration", "event_declaration"):
                for name in _declared_names(node):
                    members.add(name)
            if node.type in TYPE_NODES:
                declared = type_name(node)
                if declared:
                    members.add(declared)

        if not parameters:
            continue

        for node in walk(tree.root_node):
            if node.type not in CALLABLES:
                continue

            body = node.child_by_field_name("body")
            if body is None:
                continue

            own = set(_parameter_names(node))
            own.update(_declared_names(body))

            # a local function - and a lambda, which is inside somebody's body - can read the names of
            # the callables it is nested in
            ancestor = node.parent
            while ancestor is not None:
                if ancestor.type in CALLABLES:
                    own.update(_parameter_names(ancestor))
                    outer_body = ancestor.child_by_field_name("body")
                    if outer_body is not None:
                        own.update(_declared_names(outer_body))
                ancestor = ancestor.parent

            for identifier in walk(body):
                if identifier.type != "identifier":
                    continue

                name = identifier.text.decode("utf-8")
                if name not in parameters or name in own or name in members:
                    continue

                # `.name`, `Name.name`, `name:` and `nameof(name)`-ish uses are somebody's member
                parent = identifier.parent
                if parent is not None and parent.type in (
                        "member_access_expression", "member_binding_expression", "qualified_name",
                        "name_colon", "name_equals"):
                    continue
                if parent is not None and parent.type == "conditional_access_expression":
                    continue

                # `Foo(x, dictionary: "gem")`: an argument's name, not a variable anybody reads
                if parent is not None:
                    siblings = parent.children
                    named_argument = any(
                        sibling.type == "identifier"
                        and sibling.start_byte == identifier.start_byte
                        and index + 1 < len(siblings)
                        and siblings[index + 1].type == ":"
                        for index, sibling in enumerate(siblings))
                    if named_argument:
                        continue

                line = identifier.start_point[0] + 1
                problems.append(
                    f"{path}:{line}: '{name}' is a parameter of another method in this file, not a name "
                    f"this one has (CS0103); pass it in, or declare it here")
                break

    return problems


def _name_of(node) -> str | None:
    """The name a declaration node puts on the symbol it declares."""
    named = node.child_by_field_name("name")
    if named is not None:
        return named.text.decode("utf-8")
    return None


def _parameter_names(node) -> dict[str, int]:
    """The parameters a callable declares, by name."""
    names: dict[str, int] = {}
    list_node = node.child_by_field_name("parameters") or node.child_by_field_name("parameter_list")
    if list_node is None:
        return names
    for parameter in walk(list_node):
        if parameter.type not in ("parameter", "implicit_parameter"):
            continue
        named = _name_of(parameter) or parameter.text.decode("utf-8")
        names[named] = parameter.start_point[0] + 1
    return names


def _declared_names(scope) -> set[str]:
    """Names the scope itself introduces: locals, foreach and catch variables, pattern and lambda parameters."""
    names: set[str] = set()
    for node in walk(scope):
        if node.type == "implicit_parameter":
            names.add(node.text.decode("utf-8"))
            continue
        if node.type in ("variable_declarator", "declaration_expression", "catch_declaration", "parameter"):
            named = _name_of(node)
            if named:
                names.add(named)
            continue
        if node.type == "declaration_pattern":
            # `value is Foo named`: the pattern names its own symbol, and only the last identifier is it
            for index, child in enumerate(node.children):
                if index > 0 and child.type == "identifier":
                    names.add(child.text.decode("utf-8"))
            continue
        if node.type == "recursive_pattern":
            # `value is Foo { A: 1 } named`: a designation, only after a clause has been matched
            seen_clause = False
            for child in node.children:
                if child.type in ("property_pattern_clause", "positional_pattern_clause"):
                    seen_clause = True
                elif seen_clause and child.type == "identifier":
                    names.add(child.text.decode("utf-8"))
            continue
        if node.type == "tuple_pattern":
            # `foreach (var (index, name) in rows)` and `var (a, b) = ...`
            for child in node.children:
                if child.type == "identifier":
                    names.add(child.text.decode("utf-8"))
            continue
        if node.type == "foreach_statement":
            # `foreach (var value in values)`: the loop variable is a bare identifier between the type
            # and the `in`, with no declarator node to hang it on
            for index, child in enumerate(node.children):
                if child.type == "in":
                    if index > 0 and node.children[index - 1].type == "identifier":
                        names.add(node.children[index - 1].text.decode("utf-8"))
                    break
    return names


def blank_noise(text: str) -> str:
    """The file with comments and string literals replaced by spaces - but not their holes.

    A name in a `<see cref>` is documentation, not a reference: a doc comment may name a type the file
    never imports. But a hole in an
    interpolated string is **code**: `$"eye: {Row.Describe(eye)}"` is a call, and blanking
    it would hide exactly the kind of reference this pass exists to find. Blanks rather than
    deletions, so every offset in the result is the offset in the file.
    """
    out = list(text)
    index = 0
    length = len(text)

    def blank(start: int, end: int) -> None:
        for position in range(start, min(end, length)):
            if out[position] != "\n":
                out[position] = " "

    while index < length:
        character = text[index]

        if character == "/" and index + 1 < length and text[index + 1] == "/":
            stop = text.find("\n", index)
            stop = length if stop < 0 else stop
            blank(index, stop)
            index = stop
            continue

        if character == "/" and index + 1 < length and text[index + 1] == "*":
            stop = text.find("*/", index + 2)
            stop = length if stop < 0 else stop + 2
            blank(index, stop)
            index = stop
            continue

        # the quote, with whatever prefixes precede it: @"..." for verbatim, $"..." interpolated,
        # $@"..." for both
        quote = index
        verbatim = False
        interpolated = False
        while quote < length and quote - index < 3 and text[quote] in ("$", "@"):
            if text[quote] == "$":
                interpolated = True
            else:
                verbatim = True
            quote += 1

        if quote < length and text[quote] == '"' and (quote > index or character == '"'):
            body = quote + 1

            # a raw literal is three quotes or more, and its holes are a different shape - blanked whole
            if text[body:body + 2] == '""':
                run = 0
                while body + run < length and text[body + run] == '"':
                    run += 1
                closing = text.find('"' * run, body + run)
                stop = length if closing < 0 else closing + run
                blank(index, stop)
                index = stop
                continue

            # the literal parts are blanked run by run, and each hole is left exactly as it was
            segment = body
            cursor = body
            while cursor < length:
                if interpolated and text[cursor] == "{":
                    if cursor + 1 < length and text[cursor + 1] == "{":
                        cursor += 2
                        continue

                    blank(segment, cursor)

                    depth = 0
                    while cursor < length:
                        if text[cursor] == "{":
                            depth += 1
                        elif text[cursor] == "}":
                            depth -= 1
                            if depth == 0:
                                cursor += 1
                                break
                        cursor += 1

                    segment = cursor
                    continue

                if verbatim and text[cursor] == '"' and cursor + 1 < length and text[cursor + 1] == '"':
                    cursor += 2
                    continue
                if not verbatim and text[cursor] == "\\":
                    cursor += 2
                    continue
                if text[cursor] == '"' or (not verbatim and text[cursor] == "\n"):
                    break
                cursor += 1

            stop = min(cursor + 1, length)
            blank(segment, stop)
            index = stop
            continue

        index += 1

    return "".join(out)

def model_layer_problems(sources: dict[str, str]) -> list[str]:
    """The model may not reach for the view.

    Splitting the model into its own project used to enforce this for free: a net10.0 library could
    not name MAUI if it wanted to. The model is a folder now, in the same assembly as the XAML, so the
    rule has to be said out loud - `Models/` importing the view models, the views or MAUI itself is
    how a "model" turns into a second view model nobody can test or reason about.
    """
    problems: list[str] = []
    forbidden = ("Microsoft.Maui", "ForeverExiled.App.ViewModels", "ForeverExiled.App.Views",
                 "ForeverExiled.App.Theming", "ForeverExiled.App.Behaviors",
                 "ForeverExiled.App.Converters", "ForeverExiled.App.Themes")
    for path, text in sources.items():
        if "/Models/" not in path.replace("\\", "/"):
            continue
        for row, line in enumerate(text.splitlines(), start=1):
            imported = re.match(r"using\s+(?:static\s+)?([\w.]+)\s*;", line.strip())
            if imported is None:
                continue
            name = imported.group(1)
            for namespace in forbidden:
                if name == namespace or name.startswith(namespace + "."):
                    problems.append(
                        f"{path}:{row}: the model imports {name} — Models/ is the bottom of the tree "
                        f"and may not reach up into the view or into MAUI")
    return problems


def embedded_resource_problems() -> list[str]:
    """The resources the app loads by name, from the project that has to embed them.

    `SampleData` and `GemTags` ask for a logical name and get null back when the name is wrong: no
    exception, no log, an app with no document and no tags. The name is written twice - once as a
    constant in the C#, once as `LogicalName` in the csproj - so the check is that the two agree and
    that the file is embedded at all.
    """
    project = ROOT / "src" / "ForeverExiled.App" / "ForeverExiled.App.csproj"
    if not project.exists():
        return [f"{project.relative_to(ROOT)}: missing - there is no project to embed the dataset in"]
    xml = project.read_text(encoding="utf-8").replace("\\", "/")

    problems: list[str] = []
    for reader, settings in (("Models/SampleData.cs", "demo-snapshot.json"),
                             ("Models/GemTags.cs", "gem-tags.json")):
        source = ROOT / "src" / "ForeverExiled.App" / reader
        if not source.exists():
            problems.append(f"src/ForeverExiled.App/{reader}: missing - nothing reads {settings}")
            continue
        found = re.search(r'ResourceName\s*=\s*"([^"]+)"', source.read_text(encoding="utf-8"))
        if found is None:
            problems.append(f"src/ForeverExiled.App/{reader}: no ResourceName constant to check against "
                            f"the project's LogicalName")
            continue
        wanted = found.group(1)
        item = re.search(rf'<EmbeddedResource[^>]*Include="[^"]*{re.escape(settings)}"[^>]*>', xml)
        if item is None:
            problems.append(f"src/ForeverExiled.App/{reader}: {settings} is not an <EmbeddedResource> in "
                            f"the app project, so {reader.split('/')[-1]} loads nothing and the failure "
                            f"is silent")
        elif f'LogicalName="{wanted}"' not in item.group(0):
            logical = re.search(r'LogicalName="([^"]+)"', item.group(0))
            problems.append(f"src/ForeverExiled.App/{reader}: asks for '{wanted}' but the project embeds "
                            f"{settings} as '{logical.group(1) if logical else 'no LogicalName'}' - the "
                            f"resource comes back null and nothing says so")
    return problems


def missing_namespaces(sources: dict[str, str]) -> list[str]:
    """A type this file names, declared in a namespace this file does not have.

    CS0246/CS0103, and the cheapest possible mistake to make: `ForeverExiled.App.Models` and
    `ForeverExiled.App.ViewModels` are two namespaces in one assembly, so a `using` that is missing for
    a type in the next folder looks exactly like a type that does not exist. That is how a log line
    naming `DpsFormatter` reached a real build with no `using ForeverExiled.App.Models;` on the file.
    """
    # every type the tree declares, with the namespace that holds it - only unambiguous names qualify,
    # because a name declared twice says nothing about which one a file meant
    homes: dict[str, set[str]] = {}
    for path, text in sources.items():
        namespace = re.search(r"^\s*namespace\s+([A-Za-z0-9_.]+)", text, re.M)
        if namespace is None:
            continue
        for name in re.findall(
                r"^\s*(?:public|internal|private|protected)?\s*(?:static\s+|sealed\s+|abstract\s+|partial\s+)*"
                r"(?:class|record|struct|interface|enum)\s+([A-Za-z_]\w*)", text, re.M):
            homes.setdefault(name, set()).add(namespace.group(1))

    problems: list[str] = []
    for path, source in sources.items():
        text = blank_noise(source)
        namespace = re.search(r"^\s*namespace\s+([A-Za-z0-9_.]+)", text, re.M)
        if namespace is None:
            continue
        mine = namespace.group(1)
        imported = set(re.findall(r"^\s*using\s+([A-Za-z0-9_.]+)\s*;", text, re.M))

        # a member declared here is a member, whatever a type somewhere else is called
        members = set(re.findall(
            r"(?:public|private|protected|internal)\s+[^;\n{}()]+?\b([A-Za-z_]\w*)\s*(?:\{|;|=)", text))

        for name, holders in homes.items():
            if name in members:
                continue
            if len(holders) != 1:
                continue
            home = next(iter(holders))

            # a nested namespace sees its parents: App.WinUI resolves a type in App, which is how the
            # MAUI template's own App class reaches MauiProgram without an import
            if home == mine or home in imported:
                continue
            if mine.startswith(home + ".") or home.startswith(mine + "."):
                continue

            # only a type reference counts: `Type.Member` or `new Type(...)`. A property or method that
            # happens to share a name with a type elsewhere in the tree is not a missing namespace.
            for match in re.finditer(rf"(?<![\w.]){re.escape(name)}\b", text):
                after = text[match.end():match.end() + 8].lstrip()
                before = text[max(0, match.start() - 8):match.start()]
                if not (after.startswith(".") or before.rstrip().endswith("new")):
                    continue

                line = text.count("\n", 0, match.start()) + 1
                problems.append(
                    f"{path}:{line}: '{name}' is declared in {home}, which this file neither is nor "
                    f"imports (CS0246/CS0103); add `using {home};`")
                break

    return problems


def raw_holes(sources: dict[str, str]) -> list[str]:
    """Holes in a raw string that name nothing the file declares."""
    problems: list[str] = []
    for path, text in sources.items():
        spans = raw_string_spans(text)
        if not spans:
            continue

        # what the file says outside its literals: a name that appears nowhere there cannot be what a
        # hole meant, because a hole is filled from the method's own scope
        outside = text
        for start, end, _ in sorted(spans, reverse=True):
            outside = outside[:start] + outside[end:]
        declared = set(IDENTIFIER.findall(outside))

        for start, end, dollars in spans:
            if dollars < 2:
                continue  # one dollar interpolates on single braces; the scripts here are all double
            body = text[start:end]
            for hole in INTERPOLATION_HOLE.finditer(body):
                expression = hole.group("expression").strip()
                if not expression:
                    continue
                for match in IDENTIFIER.finditer(expression):
                    name = match.group(0)
                    if match.start() > 0 and expression[match.start() - 1] == ".":
                        continue  # a member of something that is in scope, not a name of its own
                    if name in HOLE_WORDS or name in declared:
                        continue
                    line = text.count("\n", 0, start + hole.start()) + 1
                    problems.append(
                        f"{path}:{line}: the interpolation hole {{{{{expression}}}}} names '{name}', "
                        f"which the file does not declare — the compiler reads a hole as C# and stops "
                        f"with CS0103 on a line of JavaScript")
    return problems


def split_arguments(text: str, open_paren: int) -> list[str]:
    """The top-level arguments of the call whose '(' is at `open_paren`, as source text."""
    arguments: list[str] = []
    depth = 0
    start = open_paren + 1
    for index in range(open_paren, len(text)):
        character = text[index]
        if character == "(":
            depth += 1
            continue
        if character == ")":
            depth -= 1
            if depth == 0:
                arguments.append(text[start:index])
                return arguments
            continue
        if character == "," and depth == 1:
            arguments.append(text[start:index])
            start = index + 1
    return arguments


def semantic_pass(sources: dict[str, str]) -> list[str]:
    """The errors the grammar accepts and the compiler does not.

    Both of these reached a real build once and cost a round trip:
      * CS0757 — a `partial void OnXChanged` implemented twice. The MVVM Toolkit emits exactly one
        declaration per [ObservableProperty], so one owner is the whole budget.
      * CS0246 — a type declared *inside* another type and then used by its bare name elsewhere.
        Fully qualifying it, or lifting it out, are the only two fixes.
    """
    problems: list[str] = []
    observable: set[str] = set()
    handlers: dict[str, list[str]] = {}
    nested: dict[str, tuple[str, str]] = {}
    top_level: set[str] = set()

    for path, text in sources.items():
        tree = Parser(LANGUAGE).parse(text.encode("utf-8"))
        for node in walk(tree.root_node):
            if node.type not in TYPE_NODES:
                continue
            name = type_name(node)
            container_node = node.parent.parent if node.parent is not None and node.parent.type == "declaration_list" else None
            if name and container_node is None:
                top_level.add(name)
            if name and container_node is not None and container_node.type in TYPE_NODES:
                container = type_name(container_node)
                if container:
                    nested[name] = (container, path)
        for match in re.finditer(r"\[ObservableProperty\][^;]*?\b_(\w+)\s*[;=]", text, re.S):
            field = match.group(1)
            observable.add(field[0].upper() + field[1:])
        for match in re.finditer(r"partial void On(\w+)Changed\s*\(", text):
            handlers.setdefault(match.group(1), []).append(path)

    # GestureRecognizers is a View member. A behaviour over VisualElement cannot reach it, and the
    # compiler says so in one line that is easy to read as "missing using".
    for path, text in sources.items():
        if "Behavior<VisualElement>" in text and "GestureRecognizers" in text:
            problems.append(f"{path}: a Behavior<VisualElement> reaches for GestureRecognizers, which "
                            f"lives on View — declare Behavior<View> (CS1061)")

    for name, owners in handlers.items():
        if len(owners) > 1:
            where = ", ".join(sorted({owner for owner in owners}))
            problems.append(f"partial void On{name}Changed is implemented {len(owners)} times "
                            f"(CS0757, one body allowed): {where}")
        if name not in observable:
            problems.append(f"partial void On{name}Changed implements a declaration no [ObservableProperty]"
                            f" generates (CS0751)")

    # CS0246, the one that stopped a real build: a test method wearing [Fact] in a file that never
    # imported Xunit. Every other test file has the using; one did not, and the solution would not
    # compile for it.
    for path, text in sources.items():
        if re.search(r"\[(Fact|Theory|InlineData|MemberData)\b|\bAssert\.", text) and "using Xunit;" not in text:
            problems.append(f"{path}: uses xunit without `using Xunit;` (CS0246 for Fact/FactAttribute)")

    # CS1503, the other one that stopped a real build: List<T> has no comparer constructor. HashSet and
    # Dictionary do, which is why the mistake is easy to make by analogy and invisible in review.
    for path, text in sources.items():
        for match in re.finditer(r"new\s+List<[^>;]*?>\s*\(\s*(?:StringComparer\.[A-Za-z]+|[A-Za-z_]*[Cc]omparer)\s*[),]",
                                 text):
            line = text.count("\n", 0, match.start()) + 1
            problems.append(f"{path}:{line}: List<T> is built with a comparer — List has no such "
                            f"constructor (CS1503); use a plain list, or a HashSet/Dictionary when the "
                            f"comparer is what is wanted")

    # CS0101: the same type declared twice in one namespace. A generated file and a hand-written one
    # reached for the same name — BuildInfo — and nothing here noticed until the compiler did.
    declared_types: dict[tuple[str, str], str] = {}
    for _path, text in sources.items():
        namespace = "global"
        namespaced = re.search(r"^\s*namespace\s+([A-Za-z0-9_.]+)", text, re.M)
        if namespaced is not None:
            namespace = namespaced.group(1)
        for match in re.finditer(r"^\s*(?!\s*//)[^\n]*?\b(class|record|struct|interface)\s+([A-Za-z_]\w*)",
                                 text, re.M):
            line = text[text.rfind("\n", 0, match.start()) + 1:match.end()]
            if "partial" in line:
                continue
            key = (namespace, match.group(2))
            other = declared_types.get(key)
            if other is not None and other != _path:
                problems.append(
                    f"{_path}: '{match.group(2)}' is already declared in {other} — one namespace cannot "
                    f"hold the same type twice (CS0101); rename one of them")
                continue
            declared_types.setdefault(key, _path)

    # a `params byte[][]` helper called with an array of parts. Select(...).ToArray() makes byte[][] and
    # the compiler puts it where a single part belongs (CS1503). The array on its own is fine - passing
    # an array to a params parameter uses it as the array - so what is flagged is a call with more than
    # one argument where one of them ends in a LINQ ToArray(). This one sat in the test project's own
    # fixture helper, one file away from the helper, and stopped a real build.
    spread_helpers: dict[str, set[tuple[str, int]]] = {}
    for _path, text in sources.items():
        for declaration in re.finditer(
                r"\b([A-Za-z_]\w*)\s*\(\s*params\s+byte\[\]\[\]\s+[A-Za-z_]\w*\s*\)", text):
            spread_helpers.setdefault(declaration.group(1), set()).add((_path, declaration.start()))

    for _path, text in sources.items():
        for helper in spread_helpers:
            for call in re.finditer(rf"\b{re.escape(helper)}\s*\(", text):
                if (_path, call.start()) in spread_helpers[helper]:
                    continue

                arguments = split_arguments(text, call.end() - 1)
                if len(arguments) < 2:
                    continue

                offending = any(
                    argument.rstrip().endswith(".ToArray()") and "Select(" in argument
                    for argument in arguments)
                if not offending:
                    continue

                line = text.count("\n", 0, call.start()) + 1
                problems.append(
                    f"{_path}:{line}: {helper} takes params byte[][] and is handed Select(...).ToArray() "
                    f"as one argument among several - that is a byte[][], not a byte[] (CS1503); spread "
                    f"it into a List<byte[]> and pass that array instead")

    for name, (container, declared_in) in nested.items():
        if name in top_level:
            continue  # another type of that name exists at namespace level; a bare use may bind to it
        # a member access (`.Token`) is not a type reference — only an unprefixed name is
        pattern = re.compile(rf"(?<![\w.]){re.escape(name)}\b")
        for path, text in sources.items():
            if path == declared_in:
                continue
            if pattern.search(text):
                problems.append(f"{path}: '{name}' is declared inside '{container}' but used bare — "
                                f"write {container}.{name} (CS0246)")

    # A registration is not a resolution. On unpackaged Windows the ms-appx font URI MAUI builds
    # from an alias never loads and the text stack falls back to the system face without a word, so
    # the bundled typeface only reaches the screen through the platform family set by
    # Platforms/Windows/UnpackagedFonts.cs. Dropping the call, or a face from the map, is exactly
    # the silent fallback this gate exists to stop.
    entry = "src/ForeverExiled.App/MauiProgram.cs"
    mapping = "src/ForeverExiled.App/Platforms/Windows/UnpackagedFonts.cs"
    if entry in sources:
        if "UnpackagedFonts.Register()" not in sources[entry]:
            problems.append(f"{entry}: never calls Platforms.Windows.UnpackagedFonts.Register() — "
                            f"an unpackaged Windows app renders in the system face")
        declared = re.findall(r'AddFont\(\s*"([^"]+\.ttf)"\s*,\s*"([^"]+)"\s*\)', sources[entry])
        if declared and mapping not in sources:
            problems.append(f"{mapping}: missing — it is what turns the registered aliases into a "
                            f"family the platform can actually load")
        elif declared:
            for file, alias in declared:
                if f'["{alias}"] = "{file}"' not in sources[mapping]:
                    problems.append(f"{mapping}: no platform family for the '{alias}' alias ({file})")
            if '}#{' not in sources[mapping]:
                problems.append(f"{mapping}: never builds the 'file#family' form unpackaged Windows "
                                f"resolves (the ms-appx URI does not load there)")

    # the byline under a skill's title is the gem's tags, not a count of builds: the study prints
    # "${damage} damage · ${tags}" and the app has to print the same thing from the same table
    tags_file = "src/ForeverExiled.App/Models/Resources/gem-tags.json"
    byline = "src/ForeverExiled.App/ViewModels/MainViewModel.Clusters.cs"
    if not (ROOT / tags_file).exists():
        problems.append(f"{tags_file}: missing - run python3 tools/build_gem_tags.py")

    # The dataset rides inside the assembly as embedded resources, and the name it is embedded under is
    # a string in the C# that reads it. Both halves have to agree or the loader finds nothing and the
    # failure is silent - every gem loses its tags, every screen loses its document. The file list here
    # is .cs only, so this reads the project file off disk rather than out of `sources`.
    problems.extend(embedded_resource_problems())
    problems.extend(model_layer_problems(sources))
    if byline in sources and "ToUpperInvariant()" in sources[byline]:
        problems.append(f"{byline}: uppercases something on the byline path - the study's byline is "
                        f"sentence case (\"Cold damage · Cold · Spell · Duration\"), and all-caps "
                        f"makes the damage word read as a leftover tag")
    if byline in sources and "GemTags.Line(" not in sources[byline]:
        problems.append(f"{byline}: never asks GemTags for the selected gem's tags - the byline "
                        f"would fall back to something other than the gem's own line")

    # a class share is a share of the builds we hold for that skill, so the denominator is the rows
    # we counted, not the skill's league-wide build count. The latter is what the app shipped, and
    # it read "Slayer · 5%" for a class the site puts at 34%: the ladder hands back a page of builds,
    # so every share was divided by a population roughly seven times larger than the sample.
    # The crawler that used to build a skill's classes is gone, so the guard is now aimed at the
    # thing that must not come back: a share divided by the skill's league-wide build count instead
    # of the rows the app holds.
    shares = "src/ForeverExiled.App/Models/ClassShares.cs"
    if shares in sources:
        body = sources[shares]
        if "classed.Count" not in body:
            problems.append(f"{shares}: the share denominator is no longer the classed rows — every "
                            f"percentage is diluted by whatever the count was divided by")
        if "Repair(" not in body:
            problems.append(f"{shares}: ClassShares.Repair is gone, so a cached snapshot keeps the "
                            f"diluted shares it was saved with")

    # a notable arrives in the item text as `[id|Name]`, `[id]` or `[id]Name`, and only the name may
    # reach a screen. The last form is what a source began sending, and every combination title
    # read "[affliction_notable_ancestral_echo]Ancestral Echo" until the reader learned it — so the
    # inline shape, not just the wholly-bracketed one, has to stay handled.
    parser = "src/ForeverExiled.App/Models/JewelText.cs"
    names = "src/ForeverExiled.App/Models/NotableNames.cs"
    store = "src/ForeverExiled.App/Models/SampleData.cs"
    if parser in sources:
        body = sources[parser]
        if "BracketTokenRegex().Replace(" not in body:
            problems.append(f"{parser}: ReadableName only understands a notable that is entirely "
                            f"bracketed, so `[id]Name` keeps its id and a combination title reads "
                            f"\"[affliction_notable_ancestral_echo]Ancestral Echo\"")
        if "RunsOfWhitespace" not in body:
            problems.append(f"{parser}: the whitespace left behind by a stripped token is no longer "
                            f"collapsed, so a name can print with a leading gap")
    if parser in sources and names not in sources:
        problems.append(f"{names}: missing — nothing repairs the marked-up names already stored in a "
                        f"snapshot, and the screens read those")
    if store in sources and "NotableNames.Repair(" not in sources[store]:
        problems.append(f"{store}: the bundled document is no longer repaired, so a sample saved with "
                        f"marked-up notables keeps showing \"[affliction_notable_...]\" titles")

    problems.extend(missing_namespaces(sources))
    problems.extend(parameter_leaks(sources))

    # CS0103 inside a JavaScript hole. The scripts this app hands to a browser live in interpolated raw
    # strings, and a hole naming something that is not in scope reads as ordinary C# to every other
    # check here - the grammar accepts it, the file still parses, and the mistake surfaces only when a
    # compiler says "The name 'Id' does not exist in the current context" at a line of JavaScript.
    # One did: `const id = {{Id}};` where the parameter was called tooltipId.
    problems.extend(raw_holes(sources))

    # MAUI's Windows CharacterSpacing conversion assumes a 16px em (pt * 0.0624), so a stylesheet's
    # em value has to be applied on the platform control instead of passed through the property
    tracking = "src/ForeverExiled.App/Platforms/Windows/EmCharacterSpacing.cs"
    if entry in sources and "CharacterSpacing" in "".join(sources.values()):
        if "EmCharacterSpacing.Register()" not in sources[entry]:
            problems.append(f"{entry}: never calls Platforms.Windows.EmCharacterSpacing.Register() — "
                            f"every tracking value is 2-3x too tight (MAUI converts for a 16px em)")
        if tracking not in sources:
            problems.append(f"{tracking}: missing — it is what applies letter-spacing as em")
        elif "* 1000" not in sources[tracking]:
            problems.append(f"{tracking}: no em-to-thousandths conversion — the platform unit is "
                            f"1/1000 em")
    return problems


def split_top_level(text: str) -> list[str]:
    """Split an argument list on its own commas, ignoring nested brackets and strings."""
    parts: list[str] = []
    depth = 0
    quoted = False
    current: list[str] = []
    index = 0
    while index < len(text):
        char = text[index]
        if quoted:
            current.append(char)
            if char == "\\" and index + 1 < len(text):
                current.append(text[index + 1])
                index += 2
                continue
            if char == '"':
                quoted = False
            index += 1
            continue
        if char == '"':
            quoted = True
            current.append(char)
        elif char in "([{<":
            depth += 1
            current.append(char)
        elif char in ")]}>":
            # '>' only closes a generic when something opened it; the counter takes care of it
            if char != ">" or depth > 0:
                depth = max(0, depth - 1)
            current.append(char)
        elif char == "," and depth == 0:
            parts.append("".join(current))
            current = []
        else:
            current.append(char)
        index += 1
    tail = "".join(current)
    if tail.strip(" \t\r\n"):
        parts.append(tail)
    return parts


def matching_paren(text: str, open_index: int) -> int:
    """Index just past the ')' that closes the '(' at open_index, or -1."""
    depth = 0
    quoted = False
    index = open_index
    while index < len(text):
        char = text[index]
        if quoted:
            if char == "\\":
                index += 2
                continue
            if char == '"':
                quoted = False
        elif char == '"':
            quoted = True
        elif char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
            if depth == 0:
                return index + 1
        index += 1
    return -1


# Types whose namespace `ImplicitUsings` does not import. A file that names one without a `using`
# for it does not compile — CS0246, which is exactly how `ObservableCollection` reached a real build
# in a file that only had the App's three usings. The grammar cannot see this, so it is audited here.
# Only namespaces the SDK does *not* import: `System`, `System.Collections.Generic`, `System.IO`,
# `System.Linq`, `System.Net.Http`, `System.Threading` and `System.Threading.Tasks` come from
# `ImplicitUsings`, so naming a type from those needs nothing. A qualified use
# (`System.Text.StringBuilder`) needs nothing either, hence the `(?<![\w.])`.
USING_REQUIREMENTS: list[tuple[str, str, str]] = [
    (r"(?<![\w.])ObservableCollection\s*<", "System.Collections.ObjectModel",
     "ObservableCollection"),
    (r"(?<![\w.])ReadOnlyObservableCollection\s*<", "System.Collections.ObjectModel",
     "ReadOnlyObservableCollection"),
    (r"(?<![\w.])PropertyInfo\b", "System.Reflection", "PropertyInfo"),
    (r"(?<![\w.])BindingFlags\b", "System.Reflection", "BindingFlags"),
    (r"(?<![\w.])MethodInfo\b", "System.Reflection", "MethodInfo"),
    (r"(?<![\w.])Regex\b", "System.Text.RegularExpressions", "Regex"),
    (r"(?<![\w.])JsonElement\b", "System.Text.Json", "JsonElement"),
    (r"(?<![\w.])JsonSerializer\b", "System.Text.Json", "JsonSerializer"),
    (r"(?<![\w.])JsonDocument\b", "System.Text.Json", "JsonDocument"),
    (r"(?<![\w.])Stopwatch\b", "System.Diagnostics", "Stopwatch"),
    (r"(?<![\w.])StringBuilder\b", "System.Text", "StringBuilder"),
    (r"(?<![\w.])CultureInfo\b", "System.Globalization", "CultureInfo"),
    (r"(?<![\w.])NumberStyles\b", "System.Globalization", "NumberStyles"),
    (r"(?<![\w.])ConcurrentDictionary\s*<", "System.Collections.Concurrent",
     "ConcurrentDictionary"),
    (r"(?<![\w.])IList\b(?!\s*<)", "System.Collections", "IList"),
]

COMMENT_OR_STRING = re.compile(
    r'//[^\n]*|/\*.*?\*/|@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'', re.S)


def strip_comments_and_strings(text: str) -> str:
    """Code without the noise: a type name inside a sentence is not a type reference."""
    return COMMENT_OR_STRING.sub(" ", text)


def check_usings(sources: dict[str, str]) -> list[str]:
    problems: list[str] = []
    for path, text in sources.items():
        code = strip_comments_and_strings(text)
        imported = set(re.findall(r"^\s*using\s+(?!static\b|\w+\s*=)([\w.]+)\s*;", text, re.M))
        for pattern, namespace, label in USING_REQUIREMENTS:
            if namespace in imported:
                continue
            if re.search(rf"^\s*global\s+using\s+{re.escape(namespace)}\s*;", text, re.M):
                continue
            match = re.search(pattern, code)
            if not match:
                continue
            problems.append(f"{path}: uses {label} without `using {namespace};` (CS0246)")
    return problems


CONSTRUCTOR_FILE = ""


def literal_kind(argument: str, text: str) -> str | None:
    """What a call argument obviously is: `string`, `number`, `bool`, or None when guessing.

    Only the cases a reader would not argue with. An identifier is looked up among the keyword-typed
    declarations in the same file, which is enough for the mistake this exists to catch — a renamed
    parameter leaving an `int` local in a `string` slot.
    """
    argument = argument.strip()
    if ":" in argument.split("(")[0]:  # a named argument: `showSkills: true`
        argument = argument.split(":", 1)[1].strip()
    if re.match(r'^\$?@?"', argument):
        return "string"
    if re.match(r"^[+-]?\d+(\.\d+)?[fdmM]?$", argument):
        return "number"
    if argument in {"true", "false"}:
        return "bool"
    if re.fullmatch(r"[A-Za-z_]\w*", argument):
        for kind, words in (("number", r"\b(?:int|long|float|double|decimal|short|byte)\b"),
                            ("bool", r"\bbool\b"),
                            ("string", r"\bstring\b")):
            if re.search(rf"{words}\s+{re.escape(argument)}\b", text):
                return kind
        # `var total = rows.Count > 0 ? rows[0].Count : 0;` — read the shape of the initialiser: the
        # tail of a ternary is enough, and that is exactly how `maxCombo` slipped through
        initialiser = re.search(rf"\bvar\s+{re.escape(argument)}\s*=\s*([^;\n]+);", text)
        if initialiser:
            expression = initialiser.group(1).strip()
            tail = expression.split(":")[-1].strip() if "?" in expression else expression
            if (re.fullmatch(r"[+-]?\d+(\.\d+)?", tail)
                    or tail.endswith(".Count") or tail.endswith(".Length")):
                return "number"
            if re.match(r'^\$?@?"', expression):
                return "string"
            if tail in {"true", "false"}:
                return "bool"
    return None


def declared_types(parameter: str) -> str:
    parameter = re.sub(r"^(?:this|ref|out|in|params)\s+", "", parameter.strip())
    if "=" in parameter:
        parameter = parameter.split("=", 1)[0]
    bits = parameter.split()
    return bits[0] if bits else ""


def check_constructor_arity(sources: dict[str, str]) -> list[str]:
    """`new T(...)` must pass arguments of the types T's constructor declares.

    A new parameter on a constructor is invisible until something calls it: the sources said
    `new ComboItem(combo, rank, sample, max, showSkills: false, SelectCraftCombo)` and the
    compiler answered CS1503 at three call sites in two files, one of which the change never
    touched. The arity half caught the call sites that then passed four arguments; it did not catch
    the one that still passed four, because a re-ordered signature keeps the count. So this also
    reads what each argument plainly is and compares it with the parameter it lands in.
    """
    kinds: dict[str, list[str]] = {}
    constructors: dict[str, tuple[int, float, bool]] = {}
    for text in sources.values():
        for match in re.finditer(r"(?m)^\s*(?:public|internal|protected|private)\s+(\w+)\s*\(", text):
            name = match.group(1)
            if name in {"if", "for", "while", "switch", "catch", "using", "return", "foreach", "new"}:
                continue
            end = matching_paren(text, match.end() - 1)
            if end < 0:
                continue
            params = split_top_level(text[match.end():end - 1])
            kinds[name] = [declared_types(param) for param in params]
            required = sum(1 for param in params if "=" not in param)
            variadic = any("params " in param for param in params)
            low, high, has_params = constructors.get(name, (required, len(params), False))
            constructors[name] = (min(low, required), max(high, len(params)), has_params or variadic)

    problems: list[str] = []
    for name, (low, high, variadic) in sorted(constructors.items()):
        for text_path, text in sources.items():
            for match in re.finditer(rf"\bnew\s+{re.escape(name)}\s*\(", text):
                end = matching_paren(text, match.end() - 1)
                if end < 0:
                    continue
                arguments = split_top_level(text[match.end():end - 1])
                count = len(arguments)
                row = text[:match.start()].count("\n") + 1
                if count < low or (not variadic and count > high):
                    expected = f"{low}" if low == high else f"{low}-{high}"
                    problems.append(
                        f"{text_path}:{row}: `new {name}(...)` passes {count} argument(s) but "
                        f"{name} takes {expected} (CS1503/CS1729) - a signature changed and this call "
                        f"did not follow")
                    continue

                declared = kinds.get(name, [])
                if len(declared) != count:
                    continue
                offset = 0
                for index, argument in enumerate(arguments):
                    kind = literal_kind(argument, text)
                    parameter = declared[index].lower()
                    expected_kind = ("string" if parameter in {"string", "string?"}
                                     else "number" if parameter in
                                     {"int", "int?", "long", "double", "float", "decimal", "short", "byte"}
                                     else "bool" if parameter in {"bool", "bool?"} else None)
                    if kind is None or expected_kind is None or kind == expected_kind:
                        offset += len(argument)
                        continue
                    # point at the argument, not the call: the compiler names the line it lands on
                    body = text[match.end():end - 1]
                    at = body.find(argument, offset)
                    argument_row = row + (body[:at].count("\n") if at >= 0 else 0)
                    offset += len(argument)
                    problems.append(
                        f"{text_path}:{argument_row}: `new {name}(...)` passes a {kind} as argument "
                        f"{index + 1} ({argument.strip()[:40]}) but the parameter is "
                        f"{declared[index]} (CS1503) - a signature changed and this call did not "
                        f"follow")
    return problems


def declared_names(block) -> list[tuple[str, int]]:
    """Locals a block declares itself, with the byte offset each is declared at.

    Only `local_declaration_statement` counts here: a local lives to the end of its block, while a
    foreach or catch variable lives to the end of its own statement and must not be treated as
    belonging to the block — doing that reported a legal pair of `foreach (var file ...)` loops."""
    names: list[tuple[str, int]] = []
    for child in block.children:
        if child.type != "local_declaration_statement":
            continue
        for node in walk(child):
            if node.type == "variable_declarator":
                name = node.child_by_field_name("name")
                if name is not None:
                    names.append((name.text.decode("utf-8"), name.start_byte))
    return names


def statement_variables(statement) -> list[tuple[str, int]]:
    """The variable a statement form introduces: `foreach (var x ...)`, `catch (T x)`, `for (var x`)..."""
    names: list[tuple[str, int]] = []
    if statement.type == "foreach_statement":
        left = statement.child_by_field_name("left")
        if left is not None:
            for node in walk(left):
                if node.type == "identifier" and left.type != "identifier":
                    names.append((node.text.decode("utf-8"), node.start_byte))
        if left is not None and left.type == "identifier":
            names.append((left.text.decode("utf-8"), left.start_byte))
        return names

    for child in statement.children:
        if child.type == "catch_declaration":
            name = child.child_by_field_name("name")
            if name is not None:
                names.append((name.text.decode("utf-8"), name.start_byte))
    return names


def same_node(left, right) -> bool:
    """tree-sitter hands out a fresh wrapper per access, so identity is the byte range, not `is`."""
    return (left.type == right.type
            and left.start_byte == right.start_byte
            and left.end_byte == right.end_byte)


def enclosing_names(block) -> set[str]:
    """Everything in scope inside this block: enclosing blocks' earlier locals, and the variables of
    the statements whose body this block is."""
    names: set[str] = set()
    node = block
    while node is not None:
        parent = node.parent
        if parent is None:
            break
        if parent.type == "block":
            names.update(name for name, offset in declared_names(parent) if offset < node.start_byte)
        else:
            names.update(name for name, _ in statement_variables(parent))
        node = parent
    return names


def shadowing_problems(root) -> list[tuple[int, str]]:
    """CS0136: a nested scope may not redeclare a name an enclosing scope already declared."""
    problems: list[tuple[int, str]] = []
    for block in walk(root):
        if block.type != "block":
            continue
        inner = {name for name, _ in declared_names(block)}
        if not inner:
            continue
        clash = inner & enclosing_names(block)
        if clash:
            problems.append((
                block.start_point[0] + 1,
                f"'{sorted(clash)[0]}' is declared here and in an enclosing scope (CS0136) - a "
                f"nested scope cannot redeclare it; give one of them another name"))
    return problems


TYPE_KINDS = (
    "class_declaration",
    "struct_declaration",
    "record_declaration",
    "interface_declaration",
)


def declared_member_map(root) -> tuple[dict[str, set[str]], dict[str, set[str]]]:
    """Every type this tree declares, and the members each one has.

    Two members of that map are the ones that bite: a property (`public string Name { get; set; }`)
    and a field with `[ObservableProperty]`, whose generated property is the field's name without the
    underscore. A `new Foo { Bar = ... }` that names something neither of them has is CS0117, and it is
    the one compiler error a deleted member produces that a syntax check cannot see: `_ladderItems`
    kept a deleted `BuildItem` alive, and `Sampled = true` kept a deleted `BuildRef.Sampled` alive,
    and both reached a real build before anyone noticed.
    """
    members: dict[str, set[str]] = {}
    bases: dict[str, set[str]] = {}

    for node in walk(root):
        if node.type not in TYPE_KINDS:
            continue
        name = node.child_by_field_name("name")
        if name is None:
            continue
        type_name = name.text.decode("utf-8", "replace")
        found = members.setdefault(type_name, set())

        inherited = bases.setdefault(type_name, set())
        for child in node.children:
            if child.type != "base_list":
                continue
            for base in child.children:
                if base.type in ("identifier", "generic_name", "qualified_name"):
                    inherited.add(base.text.decode("utf-8", "replace").split("<")[0].split(".")[-1])

        body = node.child_by_field_name("body")
        if body is None:
            continue

        for member in body.children:
            if member.type == "property_declaration":
                prop = member.child_by_field_name("name")
                if prop is not None:
                    found.add(prop.text.decode("utf-8", "replace"))
            elif member.type == "field_declaration":
                observable = any(
                    attribute.type == "attribute_list"
                    and b"ObservableProperty" in attribute.text
                    for attribute in member.children
                )
                for declarator in member.children:
                    if declarator.type != "variable_declaration":
                        continue
                    for assignment in declarator.children:
                        if assignment.type != "variable_declarator":
                            continue
                        field = assignment.child_by_field_name("name")
                        if field is None:
                            continue
                        field_name = field.text.decode("utf-8", "replace")
                        found.add(field_name)
                        if observable and len(field_name) > 1:
                            found.add(field_name[1].upper() + field_name[2:])

    return members, bases


def resolves(members: dict[str, set[str]], name: str) -> str:
    """The declared type a simple name refers to, or an empty string when it is not ours."""
    name = name.strip().split("<")[0].strip()
    return name if name in members else ""


# where a `new() { ... }`'s type is written, and where it stops being knowable: a lambda's, an
# argument's or another initializer's element type is not in the syntax here
DECLARATION_TYPES = {
    "method_declaration": "returns",
    "local_function_statement": "returns",
    "property_declaration": "type",
    "field_declaration": "type",
    "variable_declaration": "type",
}
TYPE_BOUNDARIES = {
    "argument",
    "argument_list",
    "lambda_expression",
    "initializer_expression",
    "object_creation_expression",
    "implicit_object_creation_expression",
    "anonymous_object_creation_expression",
}


def initializer_type(node, ancestors, members: dict[str, set[str]]) -> str:
    """What `new X { ... }` is building: the X on the `new`, or for `new() { ... }` the type of the
    declaration it is the value of. The first declaration found decides - and when it is `var`, a
    lambda or a collection element, it decides nothing and the initializer is left alone."""
    declared = node.child_by_field_name("type")
    if declared is not None:
        return resolves(members, declared.text.decode("utf-8", "replace"))

    for ancestor in reversed(ancestors):
        if ancestor.type in TYPE_BOUNDARIES:
            return ""
        field = DECLARATION_TYPES.get(ancestor.type)
        if field is None:
            continue
        declared = ancestor.child_by_field_name(field)
        if declared is None:
            return ""
        return resolves(members, declared.text.decode("utf-8", "replace"))
    return ""


def object_initializer_problems(root, members: dict[str, set[str]]) -> list[tuple[int, str]]:
    """`new Foo { Bar = ... }` where Foo has no Bar.

    Nodes are rebuilt on every access in this binding, so the enclosing declaration is carried down the
    recursive walk instead of looked up by identity afterwards.
    """
    problems: list[tuple[int, str]] = []

    def visit(node, ancestors):
        if node.type in ("object_creation_expression", "implicit_object_creation_expression"):
            initializer = next((child for child in node.children if child.type == "initializer_expression"), None)
            if initializer is not None:
                type_name = initializer_type(node, ancestors, members)
                if type_name:
                    for assignment in initializer.children:
                        if assignment.type != "assignment_expression":
                            continue
                        left = assignment.child_by_field_name("left")
                        if left is None or left.type != "identifier":
                            continue
                        member = left.text.decode("utf-8", "replace")
                        if member in members[type_name]:
                            continue
                        problems.append((
                            left.start_point.row + 1,
                            f"{type_name} has no member '{member}' - it was deleted or renamed, so this "
                            f"initializer no longer compiles (CS0117)",
                        ))

        for child in node.children:
            visit(child, ancestors + [node])

    visit(root, [])
    return problems


def check_build_stamp(text: str) -> str | None:
    """The optional diagnostic stamp must contain a valid-looking commit hash or the dev marker."""
    found = re.search(r'Head\s*=\s*"([^"]*)"', text)
    if found is None:
        return "CommitStamp.g.cs has no Head constant — run python3 tools/stamp_build.py"
    value = found.group(1)
    if value == "dev":
        return None
    if not re.fullmatch(r"[0-9a-f]{7,40}", value):
        return (f"CommitStamp.g.cs says '{value}', which is not a commit — "
                f"run python3 tools/stamp_build.py")
    return None


def main() -> int:
    parser = Parser(LANGUAGE)
    files = sorted(p for p in ROOT.rglob("*.cs") if "/obj/" not in str(p) and "/bin/" not in str(p))

    # every declared type and its members, gathered before the per-file pass: a partial class can put
    # the property in one file and the initializer in another
    members: dict[str, set[str]] = {}
    bases: dict[str, set[str]] = {}
    for path in files:
        found, inherited = declared_member_map(parser.parse(path.read_bytes()).root_node)
        for type_name, names in found.items():
            members.setdefault(type_name, set()).update(names)
        for type_name, names in inherited.items():
            bases.setdefault(type_name, set()).update(names)

    # a member inherited from a base class in this tree is a member: `class Foo : Bar` may set Bar's
    # properties in its own initializer
    for type_name in list(members):
        pending = list(bases.get(type_name, ()))
        while pending:
            base = pending.pop()
            if base not in members or base == type_name:
                continue
            members[type_name].update(members[base])
            pending.extend(bases.get(base, ()))

    failures = 0
    for path in files:
        source = path.read_bytes()
        tree = parser.parse(source)
        problems = []
        for node in walk(tree.root_node):
            if node.type == "ERROR":
                problems.append((node.start_point, "ERROR", source[node.start_byte:node.end_byte][:120]))
            elif node.is_missing:
                problems.append((node.start_point, f"missing {node.type}", b""))
        text = source.decode("utf-8", "replace")
        if path.name == "CommitStamp.g.cs":
            stamp_ok = check_build_stamp(text)
            if stamp_ok is not None:
                problems.append(((0, 0), stamp_ok, b""))
        for row, message in shadowing_problems(tree.root_node):
            problems.append(((row - 1, 0), message, b""))
        for row, message in object_initializer_problems(tree.root_node, members):
            problems.append(((row - 1, 0), message, b""))
        for match in re.finditer(r"new\[\]\s*\{\s*\}", text):
            row = text.count("\n", 0, match.start())
            problems.append(
                ((row, 0), "empty implicitly-typed array (CS0826) — name the type or Array.Empty<T>()", b""))
        # a type from another namespace needs its using: the compiler only searches the
        # enclosing namespaces, so ForeverExiled.App.ViewModels does not see .Theming
        theming_types = {"NotableWeights", "NotableText", "GemArt", "TagColors", "Palette", "CurrencyPrices"}
        uses_theming_type = any(
            node.type == "identifier" and node.text.decode("utf-8") in theming_types
            for node in walk(tree.root_node))
        if ('namespace ForeverExiled.App.Theming' not in text
                and "using ForeverExiled.App.Theming;" not in text
                and uses_theming_type):
            problems.append(
                ((0, 0), "uses a Theming type without `using ForeverExiled.App.Theming;` (CS0103)", b""))

        # the toolkit's attributes are not in the implicit usings either: a partial class that
        # gains an [ObservableProperty] without this using fails with CS0246 on every field
        toolkit_namespace = 'namespace CommunityToolkit.Mvvm' in text
        if (not toolkit_namespace
                and "using CommunityToolkit.Mvvm.ComponentModel;" not in text
                and re.search(r"\[\s*(ObservableProperty|NotifyPropertyChangedFor|NotifyCanExecuteChangedFor)\b", text)):
            problems.append(
                ((0, 0),
                 "uses a CommunityToolkit attribute without `using CommunityToolkit.Mvvm.ComponentModel;` (CS0246)",
                 b""))

        if (not toolkit_namespace
                and "using CommunityToolkit.Mvvm.Input;" not in text
                and re.search(r"\[\s*RelayCommand\b", text)):
            problems.append(
                ((0, 0),
                 "uses [RelayCommand] without `using CommunityToolkit.Mvvm.Input;` (CS0246)",
                 b""))

        if re.search(r"\bIAsyncRelayCommand\b|\bAsyncRelayCommand\b|\bnew RelayCommand\b", text):
            if not toolkit_namespace and "using CommunityToolkit.Mvvm.Input;" not in text:
                problems.append(
                    ((0, 0),
                     "uses a CommunityToolkit command without `using CommunityToolkit.Mvvm.Input;` (CS0246)",
                     b""))

        # the flex enums live in Microsoft.Maui.Layouts, not in Controls: without the using,
        # FlexDirection/FlexWrap/FlexJustify are CS0103 even though FlexLayout itself resolves
        if ('namespace Microsoft.Maui.Layouts' not in text
                and "using Microsoft.Maui.Layouts;" not in text
                and re.search(r"\b(FlexDirection|FlexWrap|FlexJustify|FlexAlignItems|FlexAlignContent|FlexAlignSelf|FlexBasis)\b", text)):
            problems.append(
                ((0, 0), "uses a flex layout enum without `using Microsoft.Maui.Layouts;` (CS0103)", b""))

        # Measure() already returns a Size in MAUI; .Request is the old Xamarin.Forms shape
        if re.search(r"Measure\s*\([^;]*\)\s*\.Request\b", text):
            problems.append(
                ((0, 0),
                 "Measure() returns a Size - .Request does not exist on it (CS1061)",
                 b""))

        # a merged-dictionary list is usually parked in a local, so follow the name rather than
        # expecting the call on the same statement as the property
        for match in re.finditer(r"var\s+(\w+)\s*=[^;]*MergedDictionaries", text):
            handle = match.group(1)
            for call in re.finditer(rf"\b{re.escape(handle)}\.Insert\s*\(", text):
                row = text[:call.start()].count("\n")
                problems.append(((row, 0),
                                 "MergedDictionaries is an ICollection — Insert() does not exist, use Add() (CS1501)",
                                 call.group(0).encode("utf-8")))

        for retired in RETIRED_TYPES:
            for match in re.finditer(rf"\b{retired}\b", text):
                row = text[:match.start()].count("\n")
                problems.append(((row, 0),
                                 f"{retired} was deleted with the scraping pipeline - nothing may "
                                 f"name it (CS0246)", b""))

        for pattern, message in LANDMINES:
            for match in re.finditer(pattern, text):
                row = text[:match.start()].count("\n")
                problems.append(((row, 0), message, match.group(0).encode("utf-8")))

        # IView has no IsVisible - it is on VisualElement. A layout that walks Layout.Children
        # (an IList<IView>) and asks the child whether it is visible fails to compile (CS1061);
        # it has to pattern-match to VisualElement, which every child of a layout is.
        for loop in re.finditer(r"foreach\s*\(\s*var\s+(\w+)\s+in\s+[^)]*?\.Children\s*\)", text):
            variable = loop.group(1)
            if re.search(rf"\b{re.escape(variable)}\s*\.\s*IsVisible\b", text):
                row = text[:loop.start()].count("\n")
                problems.append(((row, 0),
                                 "IView has no IsVisible (CS1061) - it is on VisualElement; match the "
                                 "child to VisualElement to test it", b""))

        # System.Text.Json matches property names case-sensitively by default, so a camelCase file
        # whose class says "Gems" deserializes to an empty object and says nothing. Every call here
        # has to pass options (or carry [JsonPropertyName]); this was a real defect: the gem-tag
        # table loaded as zero gems and every gem lost its tags with no error anywhere.
        for match in re.finditer(r"JsonSerializer\.Deserialize<[^<>]*(?:<[^<>]*>[^<>]*)*>\(", text):
            tail = text[match.end():match.end() + 200]
            depth, comma, index = 1, False, 0
            for index, char in enumerate(tail):
                if char in "([{":
                    depth += 1
                elif char in ")]}":
                    depth -= 1
                    if depth == 0:
                        break
                elif char == "," and depth == 1:
                    comma = True
            if not comma:
                row = text[:match.start()].count("\n")
                problems.append(((row, 0),
                                 "JsonSerializer.Deserialize without JsonSerializerOptions - the "
                                 "defaults are case-sensitive, so a camelCase file binds to nothing "
                                 "and fails silently", b""))

        # the SDK imports Microsoft.Maui.Controls globally too, so importing the WinUI control
        # namespace puts Button/Label/Border/... in two of them (CS0104). Alias what you touch.
        if "/ForeverExiled.App/" in str(path).replace("\\", "/") and re.search(
                r"^\s*using\s+Microsoft\.UI\.Xaml\.Controls\s*;", text, re.M):
            row = text[:re.search(r"^\s*using\s+Microsoft\.UI\.Xaml\.Controls\s*;", text, re.M).start()].count("\n")
            problems.append(((row, 0),
                             "`using Microsoft.UI.Xaml.Controls;` makes Button/Label/Border ambiguous "
                             "with Microsoft.Maui.Controls (CS0104) — alias the platform types",
                             b""))

        # the MAUI SDK imports Microsoft.Maui.Graphics globally, so a bare `Font` in the app is
        # ambiguous with Microsoft.Maui.Font (CS0104) — name it, or alias it
        if "/ForeverExiled.App/" in str(path).replace("\\", "/"):
            for match in re.finditer(r"(?<![\w.])Font\??\s+[A-Za-z_]\w*\s*[,)=;{]", text):
                row = text[:match.start()].count("\n")
                problems.append(((row, 0),
                                 "bare `Font` is ambiguous between Microsoft.Maui.Font and "
                                 "Microsoft.Maui.Graphics.Font (CS0104) — fully qualify it",
                                 match.group(0).encode("utf-8")))

        if text.startswith("// <auto-generated>") and "#nullable" not in text and "string?" in text:
            problems.append(
                ((0, 0), "nullable annotations without #nullable (CS8669)", b""))

        if problems:
            failures += 1
            print(f"\n{path.relative_to(ROOT)}")
            for (row, col), kind, snippet in problems[:6]:
                text = snippet.decode("utf-8", "replace").replace("\n", "\\n")
                print(f"  {row + 1}:{col + 1}  {kind}  {text}")
    sources = {str(path.relative_to(ROOT)): path.read_text(encoding="utf-8") for path in files}
    semantic = semantic_pass(sources) + check_usings(sources) + check_constructor_arity(
        {name: text for name, text in sources.items()
         if (name.replace("\\", "/").startswith("src/") or "/src/" in name.replace("\\", "/"))})
    for problem in semantic:
        print("  " + problem)

    print(f"\n{len(files)} files parsed, {failures} with syntax problems, "
          f"{len(semantic)} semantic problem(s)")
    return 1 if failures or semantic else 0


if __name__ == "__main__":
    sys.exit(main())
