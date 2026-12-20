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
SETTINGS_MODEL = APP / "Models" / "AppSettings.cs"
SETTINGS_VM = APP / "ViewModels" / "MainViewModel.Settings.cs"
SHELL_VM = APP / "ViewModels" / "MainViewModel.cs"
SETTINGS_VIEW = APP / "Views" / "SettingsView.xaml"
MOTION_OPTIONS = APP / "Services" / "MarketRowMotionOptions.cs"
XAML = APP / "Views" / "EconomyView.xaml"


def main() -> int:
    failures: list[str] = []
    diagnostics = DIAGNOSTICS.read_text(encoding="utf-8")
    behavior = BEHAVIOR.read_text(encoding="utf-8")
    market_vm = MARKET_VM.read_text(encoding="utf-8")
    settings_model = SETTINGS_MODEL.read_text(encoding="utf-8")
    settings_vm = SETTINGS_VM.read_text(encoding="utf-8")
    shell_vm = SHELL_VM.read_text(encoding="utf-8")
    settings_view = SETTINGS_VIEW.read_text(encoding="utf-8")
    motion_options = MOTION_OPTIONS.read_text(encoding="utf-8")
    xaml = XAML.read_text(encoding="utf-8")

    if "[Conditional(\"DEBUG\")]" not in diagnostics or "#if DEBUG" not in diagnostics:
        failures.append("Market diagnostics are not guarded for Debug builds")
    for token in (
        'Debug.WriteLine(\n            $"[market-perf] filter#',
        '"[market-perf] rows filter#',
        "sourceRows=",
        "categoryRows=",
        "resultRows=",
        "sizing=MeasureFirstItem",
        "scaleAllRows=",
        "sortIndex=",
        "reset=",
        "attached=",
        "loaded=",
        "flowMotion=",
        "flowAnimations=",
        "indexStarts:",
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
    if "MarketRowMotionOptions.AnimationsEnabled" not in behavior or "ShouldAnimateRow()" not in behavior:
        failures.append("Market behavior does not honor the saved row-motion preference")
    if "AnimateMarketRows { get; set; }" not in settings_model or \
            "AnimateMarketRows { get; set; } = true" in settings_model:
        failures.append("AppSettings must persist Market motion as opt-in by default")
    if 'SettingsAnimateMarketRows, Mode=TwoWay' not in settings_view:
        failures.append("SettingsView has no two-way Market row-motion toggle")
    if "OnSettingsAnimateMarketRowsChanged" not in market_vm or \
            "MarketRowMotionOptions.AnimationsEnabled = value;" not in market_vm:
        failures.append("Market row-motion setting does not update the runtime behavior preference")
    if "_settings.AnimateMarketRows = draft.AnimateMarketRows;" not in settings_vm:
        failures.append("Cancel does not restore the saved Market row-motion preference")
    if "SettingsAnimateMarketRows = _settings.AnimateMarketRows;" not in shell_vm:
        failures.append("MainViewModel does not initialize the Market row-motion setting")
    if "FOREVEREXILED_MARKET_FLOW_OFF" in diagnostics:
        failures.append("Market motion still depends on a Visual Studio environment variable")
    if "public static bool AnimationsEnabled { get; set; }" not in motion_options or \
            "AnimationsEnabled { get; set; } = true" in motion_options:
        failures.append("Market motion runtime option must default to off for smooth first launch")

    if 'ItemSizingStrategy="MeasureFirstItem"' not in xaml:
        failures.append("Market rows should use first-item sizing to avoid measuring every result")
    if "private const int MaxAnimatedRows = 8;" not in behavior or \
            "marketRow.MarketListIndex < MaxAnimatedRows" not in behavior:
        failures.append("Animated Market work is not bounded to the first eight results")
    if any(token in behavior for token in (
            "row.Measure(", "new Animation(", "row.HeightRequest", "row.Margin",
            "row.TranslationY", "row.Scale")):
        failures.append("Market reveal still changes row layout/transforms or creates custom frame animation")

    if failures:
        print(f"{len(failures)} Market diagnostics problem(s):")
        for failure in failures:
            print("  " + failure)
        return 1

    print("Market performance diagnostics: Debug-only filter timings, row realization proxies, and flow counts are wired")
    return 0


if __name__ == "__main__":
    sys.exit(main())
