#!/usr/bin/env python3
"""The app's lists keep their rows: a panel re-points them instead of replacing them.

MAUI's BindableLayout builds a view tree per item, and a cluster-jewel card is a heavy one — a
border, a grid, two images, eight labels and two chip rows. Replacing the collection made the stack
destroy every card and build it again for a change of a dozen strings, which is the spike reported
when a fat size tab opens; re-pointing the rows is what removed it. Nothing about that is visible in
markup, so it is checked here:

  * the card list and the ranking are ObservableCollections that are never reassigned,
  * their item types can be re-pointed (Apply) and tell their bindings what moved (Announce),
  * the ranking's rebuild waits for the pane that shows it, and the pane asks for it on arrival.

This fails when any of that is undone — a `Combos = ...` assignment, a list typed IReadOnlyList, an
Apply that announces nothing, or a meta pane that shows a ranking built before the last pick.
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
PANEL_VIEW = ROOT / "src" / "ForeverExiled.App" / "Views" / "PanelView.xaml"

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

    # ── the ranking waits for the pane that shows it ─────────────────────────────────────────
    if "if (!force && !IsMetaPaneActive)" not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: RebuildTopNotables no longer defers off the meta "
             "pane — every pick and size chip builds fourteen rows nobody is looking at")
    if "RebuildTopNotables(force: true)" not in shell:
        fail("ViewModels/MainViewModel.Shell.cs: the meta pane does not rebuild the ranking on "
             "arrival, so it shows what was true before the last pick")

    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print("list reuse: cards and the ranking keep their rows, the ranking waits for its pane")
    return 0


if __name__ == "__main__":
    sys.exit(main())
