#!/usr/bin/env python3
"""Guard the Market's Fragments/Threads split and Expedition Artifacts mapping."""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CATALOG = ROOT / "src" / "ForeverExiled.App" / "Services" / "CurrencyCatalog.cs"
ECONOMY = ROOT / "src" / "ForeverExiled.App" / "Services" / "EconomyService.cs"


EXPECTED_EXPEDITION_ITEMS = {
    "refreshgambler": ("Astragali", "GamblerRefreshCurrency.png"),
    "refreshsaga": ("Burial Medallion", "DannigRerollCurrency.png"),
    "refreshdealer": ("Scrap Metal", "DealerRefreshCurrency.png"),
    "refreshbarter": ("Exotic Coinage", "BarterRefreshCurrency.png"),
}


def main() -> int:
    failures: list[str] = []
    catalog = CATALOG.read_text(encoding="utf-8")
    economy = ECONOMY.read_text(encoding="utf-8")

    normalize_start = catalog.find("private static string NormalizeCategory(")
    normalize_end = catalog.find("private static string GuessCategory(", normalize_start)
    normalize = catalog[normalize_start:normalize_end] if normalize_start >= 0 and normalize_end > normalize_start else ""
    actual_thread = normalize.find('if (isThreadItem) return "Threads";')
    misplaced_thread_bucket = normalize.find(
        'if (category.Contains("thread", StringComparison.OrdinalIgnoreCase)) return "Fragments";')
    identity_checks = (
        "var isThreadItem = !isMemoryThread",
        'name.EndsWith("Thread", StringComparison.OrdinalIgnoreCase)',
        'metadata.Contains("/Items/Threads/", StringComparison.OrdinalIgnoreCase)',
    )
    if not normalize or actual_thread < 0 or misplaced_thread_bucket <= actual_thread or \
            any(check not in normalize for check in identity_checks):
        failures.append("CurrencyCatalog must use item identity for Threads and redirect other Threads-bucket rows to Fragments")

    for key, (name, image) in EXPECTED_EXPEDITION_ITEMS.items():
        pattern = rf'\["{re.escape(key)}"\]\s*=\s*new\([^\n]*"{re.escape(name)}",\s*"Artifacts",\s*"[^"]*{re.escape(image)}"\)'
        if re.search(pattern, catalog) is None:
            failures.append(f"CurrencyCatalog is missing the Artifacts mapping/icon for {name}")

    if '["Artifacts"] = new("refreshgambler", "Artifacts")' not in economy:
        failures.append("EconomyService must use the Astragali icon as the Artifacts category icon")

    if failures:
        print(f"{len(failures)} Market currency category problem(s):")
        for failure in failures:
            print("  " + failure)
        return 1

    print("Market currency categories: thread identity, fragment fallback, and four Expedition Artifacts are wired")
    return 0


if __name__ == "__main__":
    sys.exit(main())
