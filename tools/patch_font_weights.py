#!/usr/bin/env python3
"""Give the three bundled Inter faces an honest OS/2 weight class.

Why this exists
---------------
`Resources/Fonts` holds three *static* Inter instances, and each is registered as its own family
(`Inter`, `InterSemiBold`, `InterBold`) so nothing depends on the platform's weight matching. The
family name is what carries the weight — which means the files themselves never had to say what
weight they are, and they don't: all three still declare `usWeightClass = 400`.

That lie is not harmless. When a view asks for Bold, Windows compares the request with the face's
declared weight, decides the family has no bold face, and **synthesises** one — a smeared, heavier
copy of outlines that were already drawn bold. That is the "bold where it should not be" the app
showed: 700 outlines, faux-bolded on top. The same happens in reverse for a face that is asked for
regular when it is really 600.

The fix is one 16-bit field per file, in the OS/2 table: 400 / 600 / 700, which is the truth about
each face. Everything else in the file stays byte-identical — the name table keeps family
`InterSemiBold` with subfamily `Regular`, because for a single-style family that is what the name
*must* say, and rewriting strings in place would move every offset in the table.

Usage
-----
    python3 tools/patch_font_weights.py            # patch in place, report what changed
    python3 tools/patch_font_weights.py --check    # exit 1 if a face declares the wrong weight
"""
from __future__ import annotations

import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
FONTS = ROOT / "src" / "ForeverExiled.App" / "Resources" / "Fonts"

# the file name is the alias, and the alias is the weight
WEIGHTS = {"Inter.ttf": 400, "InterSemiBold.ttf": 600, "InterBold.ttf": 700}


def table_offset(data: bytes, tag: bytes) -> int | None:
    count = struct.unpack(">H", data[4:6])[0]
    for i in range(count):
        entry = 12 + 16 * i
        if data[entry:entry + 4] == tag:
            return struct.unpack(">I", data[entry + 8:entry + 12])[0]
    return None


def read_weight(data: bytes) -> int:
    offset = table_offset(data, b"OS/2")
    if offset is None:
        raise SystemExit("no OS/2 table")
    return struct.unpack(">H", data[offset + 4:offset + 6])[0]


def main() -> int:
    check = "--check" in sys.argv
    problems = 0
    for name, weight in WEIGHTS.items():
        path = FONTS / name
        if not path.exists():
            print(f"MISSING  {name}")
            problems += 1
            continue

        data = bytearray(path.read_bytes())
        offset = table_offset(bytes(data), b"OS/2")
        if offset is None:
            print(f"NO OS/2  {name}")
            problems += 1
            continue

        have = struct.unpack(">H", bytes(data[offset + 4:offset + 6]))[0]
        if have == weight:
            print(f"ok       {name} declares {have}")
            continue
        if check:
            print(f"WRONG    {name} declares {have}, should declare {weight}")
            problems += 1
            continue

        data[offset + 4:offset + 6] = struct.pack(">H", weight)
        path.write_bytes(bytes(data))
        print(f"patched  {name} {have} -> {weight}")

    return 1 if problems else 0


if __name__ == "__main__":
    raise SystemExit(main())
