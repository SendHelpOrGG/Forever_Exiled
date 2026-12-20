#!/usr/bin/env python3
"""Keep the Market performance trace useful and restricted to Debug builds."""
from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src" / "ForeverExiled.App"
DIAGNOSTICS = APP / "Diagnostics" / "MarketPerformanceDiagnostics.cs"
BEHAVIOR = APP / "Behaviors" / "MarketRowImageRevealBehavior.cs"
MARKET_VM = APP / "ViewModels" / "MainViewModel.Economy.cs"
XAML = APP / "Views" / "EconomyView.xaml"


def main() -> int:
    failures: list[str] = []
    diagnostics = DIAGNOSTICS.read_text(encoding="utf-8")
    behavior = BEHAVIOR.read_text(encoding="utf-8")
    market_vm = MARKET_VM.read_text(encoding="utf-8")
    xaml = XAML.read_text(encoding="utf-8")

    if "[Conditional(\"DEBUG\")]" not in diagnostics or "#if DEBUG" not in diagnostics:
        failures.append("Market diagnostics are not guarded for Debug builds")
    for token in (
        'Debug.WriteLine(\n            $"[market-perf] filter#',
        '"[market-perf] rows filter#',
        "sourceRows=",
        "categoryRows=",
        "resultRows=",
        "scaleAllRows=",
        "sortIndex=",
        "reset=",
        "attached=",
        "loaded=",
        "flowMotion=",
        "flowAnimations=",
        "indexStarts:",
        "FOREVEREXILED_MARKET_FLOW_OFF",
    ):
        if token not in diagnostics:
            failures.append(f"Market diagnostics are missing {token!r}")

    if "MarketPerformanceDiagnostics.BeginFilter();" not in market_vm or \
            "MarketPerformanceDiagnostics.LogFilter(" not in market_vm:
        failures.append("ApplyMarketFilter does not bracket its operation with diagnostics")
    for token in ("categoryMs", "scaleMs", "sortAndIndexMs", "resetMs", "totalTimer.Elapsed.TotalMilliseconds"):
        if token not in market_vm:
            failures.append(f"ApplyMarketFilter does not time {token}")

    for token in (
        "MarketPerformanceDiagnostics.RowAttached();",
        "MarketPerformanceDiagnostics.RowDetached();",
        "MarketPerformanceDiagnostics.RowLoaded();",
        "MarketPerformanceDiagnostics.RowUnloaded();",
        "MarketPerformanceDiagnostics.FlowStarted(",
        "MarketPerformanceDiagnostics.FlowFinished(canceled);",
    ):
        if token not in behavior:
            failures.append(f"Market row behavior is missing diagnostic hook {token}")
    if "bindable.Unloaded += OnUnloaded;" not in behavior or "bindable.Unloaded -= OnUnloaded;" not in behavior:
        failures.append("Market row behavior does not balance Loaded/Unloaded diagnostics")
    if "if (MarketPerformanceDiagnostics.FlowAnimationsDisabled)" not in behavior:
        failures.append("Market behavior has no Debug-only animation-off A/B path")

    if 'ItemSizingStrategy="MeasureAllItems"' not in xaml:
        failures.append("Market sizing strategy changed during diagnosis; keep the baseline controlled")

    if failures:
        print(f"{len(failures)} Market diagnostics problem(s):")
        for failure in failures:
            print("  " + failure)
        return 1

    print("Market performance diagnostics: Debug-only filter timings, row realization proxies, and flow counts are wired")
    return 0


if __name__ == "__main__":
    sys.exit(main())
