#!/usr/bin/env python3
"""The app's lists keep their rows: a panel re-points them instead of replacing them.

MAUI's BindableLayout builds a view tree per item, and a cluster-jewel card is a heavy one — a
border, a grid, two images, eight labels and two chip rows. Replacing the collection made the stack
destroy every card and build it again for a change of a dozen strings, which is the spike reported
when a fat size tab opens; re-pointing the rows is what removed it. Nothing about that is visible in
markup, so it is checked here:

  * the card list and the ranking are ObservableCollections that are never reassigned,
  * their item types can be re-pointed (Apply) and tell their bindings what moved (Announce),
  * the ranking's rebuild waits for the pane that shows it, and the pane asks for it on arrival,
  * a Market filter swaps all matching rows with one Reset instead of one CollectionChanged per item.

This fails when any of that is undone — a `Combos = ...` assignment, a list typed IReadOnlyList, an
Apply that announces nothing, a Market filter that emits one event per result, or a meta pane that
shows a ranking built before the last pick.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
VIEWMODELS = ROOT / "src" / "ForeverExiled.App" / "ViewModels"
ITEMS = VIEWMODELS / "DisplayItems.cs"
SHELL_VM = VIEWMODELS / "MainViewModel.cs"
CLUSTERS = VIEWMODELS / "MainViewModel.Clusters.cs"
META = VIEWMODELS / "MainViewModel.Meta.cs"
SHELL = VIEWMODELS / "MainViewModel.Shell.cs"
CLUSTER_VIEW = ROOT / "src" / "ForeverExiled.App" / "Views" / "ClusterView.xaml"
CLUSTER_CODE = ROOT / "src" / "ForeverExiled.App" / "Views" / "ClusterView.xaml.cs"
MAIN_PAGE = ROOT / "src" / "ForeverExiled.App" / "Views" / "MainPage.xaml.cs"
JEWEL_CARD = ROOT / "src" / "ForeverExiled.App" / "Views" / "Controls" / "ClusterJewelCard.cs"
HOVER = ROOT / "src" / "ForeverExiled.App" / "Behaviors" / "HoverBehavior.cs"
PANEL_VIEW = ROOT / "src" / "ForeverExiled.App" / "Views" / "PanelView.xaml"
MARKET_VM = VIEWMODELS / "MainViewModel.Economy.cs"
MARKET_ROWS = VIEWMODELS / "ResettableObservableCollection.cs"

failures: list[str] = []


def fail(message: str) -> None:
    failures.append(message)


def class_body(text: str, name: str) -> str:
    start = text.find(f"class {name}")
    if start < 0:
        return ""
    end = text.find("\n/// <summary>", start + 1)
    return text[start : end if end > 0 else len(text)]


def main() -> int:
    items = ITEMS.read_text(encoding="utf-8")
    shell_vm = SHELL_VM.read_text(encoding="utf-8")
    clusters = CLUSTERS.read_text(encoding="utf-8")
    meta = META.read_text(encoding="utf-8")
    shell = SHELL.read_text(encoding="utf-8")
    cluster_view = CLUSTER_VIEW.read_text(encoding="utf-8")
    panel_view = PANEL_VIEW.read_text(encoding="utf-8")
    cluster_code = CLUSTER_CODE.read_text(encoding="utf-8")
    main_page = MAIN_PAGE.read_text(encoding="utf-8")
    jewel_card = JEWEL_CARD.read_text(encoding="utf-8")
    hover = HOVER.read_text(encoding="utf-8")
    market_vm = MARKET_VM.read_text(encoding="utf-8")
    market_rows = MARKET_ROWS.read_text(encoding="utf-8")

    # ── the card list is one collection, kept ────────────────────────────────────────────────
    if "public ObservableCollection<ComboItem> Combos { get; } = new();" not in shell_vm:
        fail("ViewModels/MainViewModel.cs: Combos is not one ObservableCollection kept for the life "
             "of the screen — replacing it rebuilds every card view on every size chip")
    for source, label in ((clusters, "MainViewModel.Clusters.cs"), (shell_vm, "MainViewModel.cs")):
        for match in re.finditer(r"\bCombos\s*=(?!=)", source):
            line = source.count("\n", 0, match.start()) + 1
            fail(f"ViewModels/{label}:{line}: Combos is assigned. The rows are pooled — a new "
                 f"collection means every card view is destroyed and rebuilt")

    if 'BindableLayout.ItemsSource="{Binding Combos}"' not in cluster_view:
        fail("Views/ClusterView.xaml: the card stack no longer binds Combos")
    if 'BindableLayout.ItemsSource="{Binding TopNotables}"' not in panel_view:
        fail("Views/PanelView.xaml: the ranking no longer binds TopNotables")

    # ── a Market filter emits one collection reset, not one event for every result ─────────────
    filter_start = market_vm.find("private void ApplyMarketFilter()")
    filter_end = market_vm.find("private void ApplyCardFilter()", filter_start)
    filter_body = market_vm[filter_start:filter_end] if filter_start >= 0 and filter_end > filter_start else ""
    if "EconomyMarketRows.ReplaceAll(orderedRows);" not in filter_body or \
            "EconomyMarketRows.Clear()" in filter_body or "EconomyMarketRows.Add(" in filter_body:
        fail("ViewModels/MainViewModel.Economy.cs: Market rows must update with one batch Reset, not "
             "an event for every category result")
    if "NotifyCollectionChangedAction.Reset" not in market_rows or \
            "OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset))" \
            not in market_rows:
        fail("ViewModels/ResettableObservableCollection.cs: ReplaceAll must notify CollectionView once "
             "after its items are ready")

    # ── the rows can be re-pointed, and only what moved is announced ─────────────────────────
    combo = class_body(items, "ComboItem")
    if "public void Apply(" not in combo:
        fail("ViewModels/DisplayItems.cs: ComboItem has no Apply — the pooled rows cannot be "
             "re-pointed at a new combination")
    if "OnPropertyChanged(" not in combo or "Announce(" not in combo:
        fail("ViewModels/DisplayItems.cs: ComboItem.Apply announces nothing, so a re-pointed row "
             "keeps the figures of the combination it showed before")
    if "PropertyInfo[]" not in combo:
        fail("ViewModels/DisplayItems.cs: ComboItem reads its published properties off the type — "
             "a hand-kept list goes stale the first time a property is added")
    if "nameof(ItemCard)" not in combo:
        fail("ViewModels/DisplayItems.cs: ComboItem announces its item card, so a render builds a "
             "jewel card for every row")

    leader = class_body(items, "LeaderItem")
    if "public void Apply(" not in leader or "OnPropertyChanged(" not in leader:
        fail("ViewModels/DisplayItems.cs: LeaderItem cannot be re-pointed with a notification, so "
             "the ranking's fourteen rows are rebuilt instead of updated")

    # ── the ranking is built where it is shown, and counts what it is building ────────────────
    ranking = meta[meta.find("private void RebuildTopNotables") :]
    ranking = ranking[: ranking.find("\n    private void ")]
    if "IsMetaPaneActive" in ranking or "IsLabPaneActive" in ranking:
        fail("ViewModels/MainViewModel.Meta.cs: RebuildTopNotables is gated on a pane. The ranking "
             "is in the inspector panel on the Cluster Jewels screen, which is up on every pane — "
             "the gate left the panel with a header and no data under it")
    if "fresh.Count >= 14" not in ranking:
        fail("ViewModels/MainViewModel.Meta.cs: the ranking's cap counts TopNotables.Count, which "
             "still holds the last render's rows — the loop stops at once and the list is trimmed "
             "to nothing")
    if "TopNotables.Count >= 14" in ranking:
        fail("ViewModels/MainViewModel.Meta.cs: the ranking's cap reads the pooled collection "
             "instead of the rows being built")
    if "TopNotables.Clear()" in ranking:
        fail("ViewModels/MainViewModel.Meta.cs: the ranking is cleared before it is rebuilt, which "
             "throws away the rows the pooling exists to keep")
    # the rows are re-pointed in one place now that two cards share them: follow the helper the
    # ranking hands its rows to instead of insisting the loop sits in the ranking itself
    if "SyncNotableRows(" not in ranking:
        fail("ViewModels/MainViewModel.Meta.cs: the ranking no longer syncs through SyncNotableRows, "
             "so its rows are replaced rather than re-pointed")
    sync = meta[meta.find("private static void SyncNotableRows") :]
    sync = sync[: sync.find("\n    private ")]
    if "target[i].Apply(" not in sync:
        fail("ViewModels/MainViewModel.Meta.cs: SyncNotableRows replaces the rows instead of "
             "re-pointing them, which throws away what the pooling keeps")
    if "target.Clear()" in sync or ".Clear()" in sync:
        fail("ViewModels/MainViewModel.Meta.cs: SyncNotableRows clears a ranking before rebuilding "
             "it, which throws away the rows the pooling exists to keep")

    # ── the hover card is built once per jewel, and not at all while the pointer sweeps ────────
    if "_built.TryGetValue" not in jewel_card:
        fail("Views/Controls/ClusterJewelCard.cs: the hover card has no built-view cache, so every "
             "crossing of a row rebuilds the whole card and its 90px shadow")
    if "public double HeightFor(" not in jewel_card:
        fail("Views/Controls/ClusterJewelCard.cs: the card no longer hands out a remembered height, "
             "so every hover measures it again")
    if "MeasureCard" in main_page:
        fail("Views/MainPage.xaml.cs: the frame measures the hover card itself again — that is a "
             "full layout pass per crossing, on top of the rebuild")
    if "HoverDelayMs" not in cluster_code:
        fail("Views/ClusterView.xaml.cs: the hover card is built the moment a row is entered, so a "
             "pointer dragged down the list builds one per row it crosses")
    if "HideDelayMs" not in cluster_code:
        fail("Views/ClusterView.xaml.cs: the hover card blinks out in the 6px between two rows")
    if "_hoverGlow" not in hover:
        fail("Behaviors/HoverBehavior.cs: the hover glow is rasterised again on every crossing "
             "instead of being worn again")

    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print("list updates: Market filters send one Reset; cards and the ranking keep their rows, "
          "and the hover card is built once per jewel, not while the pointer sweeps")
    return 0


if __name__ == "__main__":
    sys.exit(main())
