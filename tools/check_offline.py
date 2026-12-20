#!/usr/bin/env python3
"""Enforce the approved, narrowly-scoped economy network boundary.

The app now makes public requests only for Faustus hourly digests, trade static/item labels, the
public league list and lazily requested PoE CDN icons. There is no OAuth, trade search, cookie,
poe.ninja or preview-side network source. The endpoint code is isolated under Services, and each
GGG data request carries the identifying PoeUserAgent. This checker allows only that small source
set and the exact GGG/CDN/repository hosts; new networking elsewhere remains a failure.

Checked, over everything that ships:
  1. network APIs are confined to MauiProgram + the approved Services files;
  2. source URLs use only the GGG API/CDN hosts or the repo as User-Agent contact;
  3. preview pages/scripts/styles and loaded JSON have no external requests;
  4. poe.ninja is absent from shipping source (research docs remain the record of prior decisions).

    python3 tools/check_offline.py
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src"
PREVIEW = ROOT / "preview"

URL = re.compile(r"""(?:https?)://([A-Za-z0-9.\-]+)(/[^\s\"'<>)]*)?""")
ALLOWED_NETWORK_FILES = {
    "src/ForeverExiled.App/MauiProgram.cs",
    "src/ForeverExiled.App/Services/CurrencyCatalog.cs",
    "src/ForeverExiled.App/Services/CurrencyExchangeSource.cs",
    "src/ForeverExiled.App/Services/EconomyService.cs",
    "src/ForeverExiled.App/Services/IconImageCache.cs",
    "src/ForeverExiled.App/Services/RateLimitTracker.cs",
    "src/ForeverExiled.App/Services/PoeUserAgent.cs",
}
# Static icon URIs aren't network clients, but keep their hosts and paths inside the same allowlist.
ALLOWED_URL_FILES = {
    "src/ForeverExiled.App/Services/EconomyAnalyzer.cs",
    "src/ForeverExiled.App/ViewModels/EconomyItems.cs",
}
ALLOWED_URLS = {
    ("web.poecdn.com", "/api/currency-exchange/"),
    ("web.poecdn.com", "/image/"),
    ("web.poecdn.com", "/gen/image/"),
    ("www.pathofexile.com", "/api/trade/data/static"),
    ("www.pathofexile.com", "/api/trade/data/items"),
    ("api.pathofexile.com", "/leagues"),
    ("github.com", "/SendHelpOrGG/Forever_Exiled"),
}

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
NETWORK_PACKAGES = ("System.Net.Http", "RestSharp", "WebView2", "Microsoft.Web.WebView2", "Flurl")
SHIPPING_SOURCE = (".cs", ".csproj", ".xaml")
PREVIEW_SOURCE = (".js", ".css", ".html")


def shipping_sources() -> list[Path]:
    return sorted(
        path for path in APP.rglob("*")
        if path.is_file() and path.suffix.lower() in SHIPPING_SOURCE
        and "/obj/" not in path.as_posix() and "/bin/" not in path.as_posix()
    )


def preview_sources() -> list[Path]:
    return sorted(
        path for path in PREVIEW.rglob("*")
        if path.is_file() and path.suffix.lower() in PREVIEW_SOURCE
        and path.name not in {"forever-exiled.html", "atrium-gallery.html"}
    )


def loaded_json_documents() -> list[Path]:
    return sorted(
        path for path in list(PREVIEW.rglob("*.json")) + list(APP.rglob("*.json"))
        if path.is_file() and "/obj/" not in path.as_posix() and "/bin/" not in path.as_posix()
    )


def external_urls(text: str) -> list[tuple[int, str, str, str]]:
    found: list[tuple[int, str, str, str]] = []
    for match in URL.finditer(text):
        found.append((match.start(), match.group(0).rstrip(".,;"), match.group(1).lower(), (match.group(2) or "").rstrip(".,;")))
    return found


def url_is_approved(host: str, path: str) -> bool:
    return any(host == allowed_host and path.startswith(prefix) for allowed_host, prefix in ALLOWED_URLS)


def main() -> int:
    problems: list[str] = []
    seen: set[tuple[str, int]] = set()

    def report(path: Path, text: str, at: int, message: str) -> None:
        line = text.count("\n", 0, at) + 1
        if (path.as_posix(), line) in seen:
            return
        seen.add((path.as_posix(), line))
        problems.append(f"{path.relative_to(ROOT).as_posix()}:{line}: {message}")

    counted = 0
    for path in shipping_sources():
        text = path.read_text(encoding="utf-8", errors="replace")
        relative = path.relative_to(ROOT).as_posix()
        counted += 1

        for pattern in NETWORK_APIS:
            for match in re.finditer(pattern, text):
                if relative not in ALLOWED_NETWORK_FILES:
                    report(path, text, match.start(),
                           f"network API `{match.group(0)}` is outside the approved economy source boundary")

        for at, url, host, url_path in external_urls(text):
            # XAML namespace declarations are identifiers, not requests.
            if host in {"schemas.microsoft.com", "schemas.openxmlformats.org", "www.w3.org", "json.schemastore.org"}:
                continue
            if relative in ALLOWED_NETWORK_FILES or relative in ALLOWED_URL_FILES:
                if not url_is_approved(host, url_path):
                    report(path, text, at, f"unapproved runtime URL `{url}`")
            else:
                report(path, text, at, f"external URL `{url}` in shipping source")

        for package in NETWORK_PACKAGES:
            if f'PackageReference Include="{package}"' in text:
                report(path, text, text.index(package), f"package `{package}` brings an unapproved network client into the build")

        if "poe.ninja" in text.lower():
            report(path, text, text.lower().index("poe.ninja"), "poe.ninja appears in shipping source; v1 is GGG Faustus-only")

    for path in preview_sources():
        text = path.read_text(encoding="utf-8", errors="replace")
        counted += 1
        for at, url, host, _ in external_urls(text):
            # SVG namespace URIs identify document vocabularies; they are not fetched resources.
            if host in {"schemas.microsoft.com", "schemas.openxmlformats.org", "www.w3.org", "json.schemastore.org"}:
                continue
            report(path, text, at, f"external URL `{url}` in the preview")

    for path in loaded_json_documents():
        text = path.read_text(encoding="utf-8", errors="replace")
        counted += 1
        for at, url, _, _ in external_urls(text):
            report(path, text, at, f"external URL `{url}` in a JSON document loaded by the app or preview")

    for problem in problems:
        print(problem)

    if problems:
        print(f"\nnetwork policy: {len(problems)} problem(s)")
        return 1

    print(f"network policy: {counted} files - only the approved public GGG/CDN sources are reachable; "
          "no OAuth, trade search, poe.ninja or preview requests")
    return 0


if __name__ == "__main__":
    sys.exit(main())
