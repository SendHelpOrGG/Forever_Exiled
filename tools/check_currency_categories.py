#!/usr/bin/env python3
"""Guard Market category rules and catalog crosswalks for exposed item icons."""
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

EXPECTED_ESSENCE_ICON_MAPPINGS = {
    "anguish2": (
        "Anguish5", "Screaming Essence of Anguish",
        "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Bbmd1aXNoNSIsInNjYWxlIjoxfV0/f1577676f8/Anguish5.png",
    ),
    "loathing1": (
        "Loathing4", "Wailing Essence of Loathing",
        "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Mb2F0aGluZzQiLCJzY2FsZSI6MX1d/77278edd37/Loathing4.png",
    ),
    "zeal1": (
        "Zeal4", "Wailing Essence of Zeal",
        "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9aZWFsNCIsInNjYWxlIjoxfV0/a4af1958b7/Zeal4.png",
    ),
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

    essence_normalization = (
        'const string currencyEssencePrefix = "currencyessence";',
        "leaf = leaf[currencyEssencePrefix.Length..];",
    )
    if any(check not in catalog for check in essence_normalization):
        failures.append("CurrencyCatalog must normalize CurrencyEssence metadata before resolving Essence aliases")

    # Orb of Scouring is CurrencyConvertToNormal and Orb of Annulment is CurrencyRemoveMod. A seed
    # that maps a real metadata key to the wrong display name produces two Market rows with one name.
    for needle, why in [
        ('Currency("CurrencyConvertToNormal", "Orb of Scouring", "scour")',
         "CurrencyConvertToNormal must seed Orb of Scouring"),
        ('Currency("CurrencyRemoveMod", "Orb of Annulment", "annul")',
         "CurrencyRemoveMod must seed Orb of Annulment"),
        ('Currency("CurrencyAddModToRare", "Exalted Orb", "exalted")',
         "CurrencyAddModToRare must seed Exalted Orb"),
        ('Currency("CurrencyUpgradeMagicToRare", "Regal Orb", "regal")',
         "CurrencyUpgradeMagicToRare must seed Regal Orb"),
    ]:
        if needle not in catalog:
            failures.append("CurrencyCatalog: " + why)
    for wrong in (
        'Currency("CurrencyRemoveMod", "Orb of Scouring"',
        'Currency("CurrencyAddModToRare", "Regal Orb"',
        'Currency("CurrencyAnnulment"',
    ):
        if wrong in catalog:
            failures.append("CurrencyCatalog: seed uses a wrong metadata key/name pair: " + wrong)

    if 'DucatAbyssal.png' not in catalog:
        failures.append("CurrencyCatalog: Merrick's Ducat is missing its DucatAbyssal icon")

    if ('Metadata/Items/DivinationCards/DivinationCardDeck' not in catalog
            or 'Deck.png' not in catalog
            or '["ddeck"]' in catalog):
        failures.append("CurrencyCatalog: Stacked Deck must use DivinationCardDeck metadata, Deck.png art, and no wrong ddeck alias")
    if 'metadata.Contains("DivinationCardDeck"' not in catalog:
        failures.append("CurrencyCatalog: Stacked Deck must classify as Currency, not Divination Cards")
    analyzer = (ROOT / "src" / "ForeverExiled.App" / "Services" / "EconomyAnalyzer.cs").read_text(encoding="utf-8")
    if 'isStackedDeck' not in analyzer:
        failures.append("EconomyAnalyzer: Stacked Deck must keep its own Deck art instead of the shared divination card icon")

    for key, (catalog_alias, name, image) in EXPECTED_ESSENCE_ICON_MAPPINGS.items():
        expected_line = f'["{key}"] = new("{catalog_alias}", "{name}", "Essences", "{image}"),'
        if expected_line not in catalog:
            failures.append(f"CurrencyCatalog is missing the exact icon crosswalk for {name}")

    if '["Artifacts"] = new("refreshgambler", "Artifacts")' not in economy:
        failures.append("EconomyService must use the Astragali icon as the Artifacts category icon")

    if failures:
        print(f"{len(failures)} Market currency category problem(s):")
        for failure in failures:
            print("  " + failure)
        return 1

    print("Market catalog: thread identity, Expedition categories, and the remaining Essence icon crosswalks are wired")
    return 0


if __name__ == "__main__":
    sys.exit(main())
