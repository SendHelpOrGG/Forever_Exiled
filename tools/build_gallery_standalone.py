#!/usr/bin/env python3
"""Build the ten-palette design study as one file.

`preview/designs/` is a gallery that expects the server on 8081: a stylesheet, a script, and art under
`preview/assets/` that the script composes into paths at runtime (`../assets/gems/<slug>.png`,
`../assets/splash/<plate>.jpg`). This packs that page - the header, the ten directions, every palette,
the plate art, the gem icons, the ascendancy portraits - into a single HTML file that opens from disk.

    python3 tools/build_gallery_standalone.py            # -> preview/atrium-gallery.html
    python3 tools/build_gallery_standalone.py --check    # exit 1 when the file is behind its sources

Two things make a served page work as a lone file, and the app's mirror uses the same two. The asset
base the script composes from is pointed at a token instead of a directory, and an observer swaps
anything carrying that token for its data URI as the gallery builds its DOM - because the paths are
template strings, not markup, and no amount of rewriting the HTML would reach them. Art over 400 kB is
downscaled to 1400 px first, which is what keeps this in megabytes rather than the forty the print-size
plates weigh.

The gallery is not the app. `forever-exiled.html` (tools/build_standalone.py) is the working mirror:
this file is the design study - ten palettes of the same layout, the frames and their hover states.
"""
from __future__ import annotations

import argparse
import base64
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PREVIEW = ROOT / "preview"
DESIGNS = PREVIEW / "designs"
SOURCE = DESIGNS / "index.html"
TARGET = PREVIEW / "atrium-gallery.html"

# what the study actually draws: the ten frames use gem icons, ascendancy portraits and their
# classes' icons, the three cluster base plates, the two unique jewel icons, the wordmark, and one
# splash plate per destination. Everything else under assets/ (the print plates, the source art) is
# for other pages.
ASSET_DIRS = ("gems", "asc", "asc_icons", "splash", "fonts")
ASSET_FILES = (
    "cluster_large.png",
    "cluster_medium.png",
    "cluster_small.png",
    "unique_voices.png",
    "unique_megalomaniac.png",
    "logo.png",
)

SHRINK_OVER = 400_000
SHRINK_TO = "1400x1400>"

# the base the study composes its paths from, and the token this file swaps it for
BASE_LINE = "const A = '../assets';"
BASE_TOKEN = "__FE__"

MIME = {
    ".png": "image/png",
    ".jpg": "image/jpeg",
    ".jpeg": "image/jpeg",
    ".webp": "image/webp",
    ".svg": "image/svg+xml",
    ".ttf": "font/ttf",
    ".woff2": "font/woff2",
}

# the swap: anything whose src or style still carries the token gets its data URI. It runs before the
# gallery's own script and watches the tree, because every image in every frame is built by innerHTML.
SHIM = """<script>
window.__FE_ASSETS__ = __ASSETS__;
(function () {
  var BASE = '__FE__/';
  var A = window.__FE_ASSETS__;
  function uri(path) { return path && path.indexOf(BASE) === 0 ? A[path.slice(BASE.length)] : null; }
  function fix(el) {
    if (!el.getAttribute) { return; }
    var src = el.getAttribute('src');
    var swapped = uri(src);
    if (swapped) { el.setAttribute('src', swapped); }
    var style = el.getAttribute('style');
    if (style && style.indexOf(BASE) >= 0) {
      el.setAttribute('style', style.replace(/__FE__\\/([^"')\\s]+)/g, function (m, p) { return A[p] || m; }));
    }
  }
  function scan(root) {
    if (!root || root.nodeType !== 1) { return; }
    fix(root);
    root.querySelectorAll('[src],[style]').forEach(fix);
  }
  new MutationObserver(function (records) {
    records.forEach(function (record) {
      record.addedNodes.forEach(scan);
    });
  }).observe(document.documentElement, { childList: true, subtree: true });
  document.addEventListener('DOMContentLoaded', function () { scan(document.documentElement); });
})();
</script>
"""


def collect() -> list[Path]:
    files: list[Path] = []
    for folder in ASSET_DIRS:
        root = PREVIEW / "assets" / folder
        if root.is_dir():
            files.extend(sorted(p for p in root.rglob("*") if p.is_file() and p.suffix.lower() in MIME))
    for name in ASSET_FILES:
        path = PREVIEW / "assets" / name
        if path.exists():
            files.append(path)
    return files


def data_uris(files: list[Path], workdir: Path) -> dict[str, str]:
    assets: dict[str, str] = {}
    for path in files:
        relative = path.relative_to(PREVIEW / "assets").as_posix()
        suffix = path.suffix.lower()
        payload = path.read_bytes()

        if len(payload) > SHRINK_OVER and suffix in (".png", ".jpg", ".jpeg"):
            shrunk = workdir / (path.stem + suffix)
            if suffix == ".png":
                subprocess.run(["convert", str(path), "-resize", SHRINK_TO, "-strip", str(shrunk)], check=True)
            else:
                subprocess.run(
                    ["convert", str(path), "-resize", SHRINK_TO, "-strip", "-quality", "78", str(shrunk)],
                    check=True,
                )
            payload = shrunk.read_bytes()

        assets[relative] = f"data:{MIME[suffix]};base64,{base64.b64encode(payload).decode('ascii')}"

    return assets


def inline_css(text: str, assets: dict[str, str]) -> str:
    return re.sub(
        r"url\((?![\\\"']?data:)([\\\"']?)((?:\.\./)?assets/[^\\\"')]+)\1\)",
        lambda match: "url(%s)" % assets.get(
            match.group(2).split("assets/", 1)[1], match.group(0)),
        text,
    )


def build(workdir: Path) -> str:
    html = SOURCE.read_text(encoding="utf-8")
    css = (DESIGNS / "designs.css").read_text(encoding="utf-8")
    js = (DESIGNS / "designs.js").read_text(encoding="utf-8")

    if BASE_LINE not in js:
        raise SystemExit(f"designs.js no longer says {BASE_LINE!r} - the asset base moved")
    js = js.replace(BASE_LINE, f"const A = '{BASE_TOKEN}';", 1)

    assets = data_uris(collect(), workdir)
    if not assets:
        raise SystemExit("no assets collected - the gallery would render with no art")

    # the study's fonts come from the same stylesheet the app's mirror uses, inlined the same way
    fonts = inline_css((PREVIEW / "fonts.css").read_text(encoding="utf-8"), assets)

    # ...and then out of the swap map: the three weights are in that stylesheet as data URIs now, and
    # carrying them here as well would put three megabytes of the same font into the file twice
    assets = {key: value for key, value in assets.items() if not key.startswith("fonts/")}

    html = html.replace('<link rel="stylesheet" href="designs.css">', "<style>%s</style>" % inline_css(css, assets))
    html = html.replace('<link rel="stylesheet" href="../fonts.css">', "<style>%s</style>" % fonts)
    html = html.replace('<script src="designs.js"></script>',
                        SHIM.replace("__ASSETS__", json.dumps(assets)) + "<script>%s</script>" % js)
    if 'href="designs.css"' in html or 'src="designs.js"' in html or 'href="../fonts.css"' in html:
        raise SystemExit("a stylesheet or script link survived - the page would need the server")

    return html


def main() -> None:
    parser = argparse.ArgumentParser(description="Pack the design study into one HTML file.")
    parser.add_argument("--check", action="store_true", help="exit 1 when the file is behind its sources")
    args = parser.parse_args()

    with tempfile.TemporaryDirectory() as work:
        built = build(Path(work))

    if args.check:
        if not TARGET.exists() or TARGET.read_text(encoding="utf-8") != built:
            print("atrium-gallery.html is behind its sources - run tools/build_gallery_standalone.py")
            sys.exit(1)
        print("atrium-gallery.html is current")
        return

    TARGET.write_text(built, encoding="utf-8")
    print(f"gallery: {TARGET.relative_to(ROOT)} - {TARGET.stat().st_size / 1_000_000:.2f} MB")


if __name__ == "__main__":
    main()
