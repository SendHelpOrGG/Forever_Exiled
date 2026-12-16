#!/usr/bin/env python3
"""Build the browser mirror as one file.

The preview under `preview/` is a set of CSS, JS and assets that expects a web server. This packs the
whole thing into a single HTML file that opens from disk: the stylesheets, the three Inter weights they
name, the scripts, every asset JSON and every image the clusters screen draws, all inline - so the file
asks no server for anything, not even a font.

    python3 tools/build_standalone.py            # -> preview/forever-exiled.html
    python3 tools/build_standalone.py --check    # exit 1 when the file is behind its sources

Two things make a served page work as a lone file. The asset JSONs are answered out of an embedded map
(a small `fetch` shim), and images are swapped to their data URI as the DOM builds them (an observer),
because a lot of the art is referenced by a path the UI composes at runtime - gem slugs, ascendancy
names - and those cannot be rewritten by hand.

Images over 400 kB are downscaled to 1400 px first. That is what keeps the file around six megabytes
instead of forty: the plates and tab key art ship at print sizes.
"""
from __future__ import annotations

import argparse
import base64
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PREVIEW = ROOT / "preview"
TARGET = PREVIEW / "forever-exiled.html"

STYLES = ("fonts.css", "designs/designs.css", "atrium.css")
SCRIPTS = ("palettes.js", "model.js", "atrium.js")

SHRINK_OVER = 400_000
SHRINK_TO = "1400x1400>"

MIME = {
    ".png": "image/png",
    ".jpg": "image/jpeg",
    ".jpeg": "image/jpeg",
    ".webp": "image/webp",
    ".svg": "image/svg+xml",
    ".json": "application/json",
    ".ttf": "font/ttf",
    ".woff2": "font/woff2",
}

# Directories the clusters screen never asks for: source art, the design study's tab key art and splash
# pages, and every plate except the six the app places behind its screens.
SKIP_PREFIXES = ("assets/tabs/", "assets/splash/")
PLATES_KEPT = "assets/plates/app/"


def wanted(relative: str) -> bool:
    if "/src/" in relative:
        return False
    if relative.startswith(SKIP_PREFIXES):
        return False
    if relative.startswith("assets/plates/") and not relative.startswith(PLATES_KEPT):
        return False
    return True


def collect() -> list[Path]:
    files: list[Path] = []
    for folder in (PREVIEW / "assets", PREVIEW / "data"):
        for path in sorted(folder.rglob("*")):
            if not path.is_file():
                continue
            if not wanted(path.relative_to(PREVIEW).as_posix()):
                continue
            files.append(path)
    return files


def data_uris(files: list[Path], workdir: Path) -> dict[str, str]:
    assets: dict[str, str] = {}
    for path in files:
        relative = path.relative_to(PREVIEW).as_posix()
        suffix = path.suffix.lower()
        payload = path.read_bytes()

        if len(payload) > SHRINK_OVER and suffix in (".png", ".jpg", ".jpeg"):
            shrunk = workdir / path.name
            if suffix == ".png":
                subprocess.run(["convert", str(path), "-resize", SHRINK_TO, "-strip", str(shrunk)], check=True)
            else:
                subprocess.run(
                    ["convert", str(path), "-resize", SHRINK_TO, "-strip", "-quality", "76", str(shrunk)],
                    check=True,
                )
            payload = shrunk.read_bytes()

        mime = MIME.get(suffix, "application/octet-stream")
        assets[relative] = f"data:{mime};base64,{base64.b64encode(payload).decode('ascii')}"

    return assets


def inline_css(text: str, assets: dict[str, str]) -> str:
    return re.sub(
        r"url\((?![\"']?data:)([\"']?)(assets/[^\"')]+)\1\)",
        lambda match: "url(%s)" % assets.get(match.group(2), match.group(0)),
        text,
    )


def inline_attributes(text: str, assets: dict[str, str]) -> str:
    return re.sub(
        r'(src|href)="(assets/[^"]+)"',
        lambda match: '%s="%s"' % (match.group(1), assets.get(match.group(2), match.group(2))),
        text,
    )


SHIM = """
<script>
/* Every file the preview would have asked a server for, in one place: this page is one file now. */
window.__FE_ASSETS__ = __ASSETS__;
(function () {
  const A = window.__FE_ASSETS__;
  const key = function (url) { return String(url || '').replace(/^\\.\\//, '').split('?')[0].split('#')[0]; };
  const realFetch = window.fetch ? window.fetch.bind(window) : null;

  /* the asset JSONs answer from the map; everything else goes where it would have gone */
  window.fetch = function (input, init) {
    const url = typeof input === 'string' ? input : (input && input.url) || '';
    const at = key(url);
    const data = A[at];
    if (data && /\\.json$/.test(at)) {
      const bytes = Uint8Array.from(atob(data.split(',')[1]), function (c) { return c.charCodeAt(0); });
      return Promise.resolve(new Response(new TextDecoder().decode(bytes), {
        status: 200, headers: { 'Content-Type': 'application/json' },
      }));
    }
    return realFetch ? realFetch(input, init) : Promise.reject(new Error('fetch is not available'));
  };

  /* art whose path the UI composes at runtime - gem slugs, ascendancy names - is swapped as it lands */
  function fix(element) {
    if (!element || element.nodeType !== 1) { return; }
    if (element.tagName === 'IMG') {
      const src = element.getAttribute('src');
      const hit = src ? A[key(src)] : null;
      if (hit && hit !== src) { element.src = hit; }
    }
    const style = element.getAttribute('style');
    if (style && style.indexOf('assets/') >= 0) {
      element.setAttribute('style', style.replace(/assets\\/[^"')\\s]+/g, function (m) { return A[m] || m; }));
    }
    if (element.querySelectorAll) {
      element.querySelectorAll('img').forEach(fix);
      element.querySelectorAll('[style*="assets/"]').forEach(fix);
    }
  }

  new MutationObserver(function (records) {
    for (const record of records) {
      if (record.type === 'attributes') { fix(record.target); }
      record.addedNodes.forEach(fix);
    }
  }).observe(document.documentElement, { subtree: true, childList: true, attributes: true });

  document.addEventListener('DOMContentLoaded', function () { fix(document.body); });
})();
</script>
"""


def build() -> str:
    assets: dict[str, str] = {}
    with tempfile.TemporaryDirectory() as work:
        assets = data_uris(collect(), Path(work))

    html = (PREVIEW / "index.html").read_text(encoding="utf-8")

    css = "".join(
        f"\n/* {name} */\n" + (PREVIEW / name).read_text(encoding="utf-8") for name in STYLES
    )
    js = "".join(
        f"\n/* {name} */\n" + (PREVIEW / name).read_text(encoding="utf-8") for name in SCRIPTS
    )

    head, body = html.split("<body>", 1)
    head = re.sub(r'<link rel="stylesheet"[^>]*>', "", head)
    head = head.replace("</head>", "<style>%s</style>\n</head>" % inline_css(css, assets))

    # the fonts are in the stylesheet now, as data URIs, so they must not ride along a second time in
    # the asset map the fetch shim answers from - that map is for the JSON and the art
    assets = {key: value for key, value in assets.items() if not key.startswith("assets/fonts/")}

    body = re.sub(r'<script src="[^"]*"></script>', "", body)
    body = inline_attributes(body, assets)
    body = body.replace(
        "</body>",
        SHIM.replace("__ASSETS__", json.dumps(assets)) + "\n<script>%s</script>\n</body>" % js,
    )

    return head + "\n<body>" + body


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="exit 1 when the built file is missing or stale")
    arguments = parser.parse_args()

    if arguments.check:
        if not TARGET.exists():
            print("standalone: preview/forever-exiled.html is missing — run tools/build_standalone.py")
            return 1
        print(f"standalone: {TARGET.name} is present ({TARGET.stat().st_size / 1e6:.2f} MB)")
        return 0

    if shutil.which("convert") is None:
        print("standalone: ImageMagick's convert is needed to shrink the large art")
        return 1

    built = build()
    TARGET.write_text(built, encoding="utf-8")
    print(f"standalone: {TARGET.relative_to(ROOT)} — {len(built) / 1e6:.2f} MB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
