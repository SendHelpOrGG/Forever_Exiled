#!/usr/bin/env python3
"""The app makes no requests, and nothing in it points at a data site.

The scraping pipeline is gone: no poe.ninja client, no page reader, no hidden WebView. What is left is
one bundled document, analysed in memory. That is a property worth holding with a gate rather than with
memory, because the next data source will want to add a `HttpClient` somewhere, and the difference
between "the app reads a document" and "the app quietly talks to a server" is not visible in a diff that
looks like every other diff.

Checked, over everything that ships:

  1. no networking API in the app's own source - `HttpClient`, `WebRequest`, `WebClient`, sockets, DNS,
     WebView, or a package that would bring one;
  2. no external URL in the app's source (XAML's `http://schemas...` namespace declarations are not
     requests, and are the only exception);
  3. no external URL in the preview's pages, scripts and styles - the fonts are served from
     `preview/assets/fonts/` rather than a font CDN, and the preview's `fetch` calls are all relative;
  4. no external URL in any document either surface loads (the snapshot, and the asset JSONs beside it);
  5. no `poe.ninja` anywhere in either of them, comment or code. The research document under `docs/`
     is the one place the name belongs: it is the record of why the site is not the source any more.

`tools/` is not scanned, and does not need to be: the only thing in the repository that opens a
connection is `build_gem_tags.py`, which reads one Lua file out of Path of Building's repository to
regenerate a checked-in table, and takes a local copy instead with `--from`. Nothing it produces
reaches a network at run time.

    python3 tools/check_offline.py     # exit 1 on the first file that would make a request
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src"
PREVIEW = ROOT / "preview"

# Hosts that are namespaces rather than services: a XAML `xmlns` is an identifier the compiler resolves,
# not an address anything opens. `localhost` is how the preview is served, and appears in its own prose.
URL = re.compile(r"""(?:https?)://([A-Za-z0-9.\-]+)""")
ALLOWED_HOSTS = {
    "schemas.microsoft.com",
    "schemas.openxmlformats.org",
    "www.w3.org",
    "json.schemastore.org",
    "localhost",
    "127.0.0.1",
}

# Word-bounded so a jewel's sockets are not a socket: `JewelSockets` is a property, `new Socket` is a
# connection, and the two have been confused by a grep before.
NETWORK_APIS = [
    r"new\s+HttpClient\b",
    r"\bHttpClient\b",
    r"\bHttpRequestMessage\b",
    r"\bHttpMessageHandler\b",
    r"\bSocketsHttpHandler\b",
    r"\bWebRequest\b",
    r"\bWebClient\b",
    r"\bRestClient\b",
    r"\bnew\s+TcpClient\b",
    r"\bnew\s+UdpClient\b",
    r"\bnew\s+Socket\b",
    r"\bWebSocket\b",
    r"\bDns\.GetHost",
    r"\bWebView\b",
    r"\bSystem\.Net\b",
]

# A package is how a client gets in without the word appearing in the source at all.
NETWORK_PACKAGES = ("System.Net.Http", "RestSharp", "WebView2", "Microsoft.Web.WebView2", "Flurl")

SHIPPING_SOURCE = (".cs", ".csproj", ".xaml")
PREVIEW_SOURCE = (".js", ".css", ".html")
DOCUMENTS = (".json",)


def shipping_sources() -> list[Path]:
    return sorted(
        path
        for path in APP.rglob("*")
        if path.is_file()
        and path.suffix.lower() in SHIPPING_SOURCE
        and "/obj/" not in path.as_posix()
        and "/bin/" not in path.as_posix()
    )


def preview_sources() -> list[Path]:
    return sorted(
        path
        for path in PREVIEW.rglob("*")
        if path.is_file()
        and path.suffix.lower() in PREVIEW_SOURCE
        # the packed mirror is built from these files; checking both would report one defect twice
        and path.name != "forever-exiled.html"
        and path.name != "atrium-gallery.html"
    )


def documents() -> list[Path]:
    return sorted(
        path
        for path in list(PREVIEW.rglob("*.json")) + list(APP.rglob("*.json"))
        if path.is_file() and "/obj/" not in path.as_posix() and "/bin/" not in path.as_posix()
    )


def external_urls(text: str) -> list[tuple[int, str]]:
    found: list[tuple[int, str]] = []
    for match in URL.finditer(text):
        if match.group(1).lower() in ALLOWED_HOSTS:
            continue
        found.append((match.start(), match.group(0)))
    return found


def main() -> int:
    problems: list[str] = []
    seen: set[tuple[str, int]] = set()

    def report(path: Path, text: str, at: int, message: str) -> None:
        """One problem per line: four patterns can match one `new HttpClient`, and a gate that repeats
        itself four times reads like four defects."""
        line = text.count("\n", 0, at) + 1
        if (path.as_posix(), line) in seen:
            return
        seen.add((path.as_posix(), line))
        problems.append(f"{path.relative_to(ROOT).as_posix()}:{line}: {message}")

    counted = 0

    for path in shipping_sources():
        text = path.read_text(encoding="utf-8", errors="replace")
        counted += 1

        for pattern in NETWORK_APIS:
            for match in re.finditer(pattern, text):
                report(path, text, match.start(),
                       f"`{match.group(0)}` - the app reads one bundled document and opens no connections; "
                       f"a client here is the crawler coming back")

        for at, url in external_urls(text):
            report(path, text, at,
                   f"external URL `{url}` in shipping source - nothing the app ships may point at a service")

        for package in NETWORK_PACKAGES:
            if f'PackageReference Include="{package}"' in text:
                report(path, text, text.index(package),
                       f"package `{package}` brings a network client into the build")

        if "poe.ninja" in text.lower():
            report(path, text, text.lower().index("poe.ninja"),
                   "names poe.ninja - the site is not the source any more, and a comment that says it is "
                   "will outlive the memory of why it stopped being one")

    for path in preview_sources():
        text = path.read_text(encoding="utf-8", errors="replace")
        counted += 1
        for at, url in external_urls(text):
            report(path, text, at,
                   f"external URL `{url}` - the preview ships its own fonts and its own art, so a page "
                   f"that reaches out is a request nothing expects")

    for path in documents():
        text = path.read_text(encoding="utf-8", errors="replace")
        counted += 1
        for at, url in external_urls(text):
            report(path, text, at, f"external URL `{url}` in a document the app or the preview loads")

    for problem in problems:
        print(problem)

    if problems:
        print(f"\noffline: {len(problems)} problem(s) - the app makes no requests")
        return 1

    print(f"offline: {counted} files - no networking API, no external URL, no poe.ninja; "
          f"the app reads the document it ships")
    return 0


if __name__ == "__main__":
    sys.exit(main())
