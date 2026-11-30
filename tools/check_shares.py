#!/usr/bin/env python3
"""A share on the cluster screen is of the builds that run a jewel of that size, and says so.

The report behind this: five players out of nineteen sampled builds all running the same medium
combination were printed as 10% each, because the fourteen who run no cluster jewel were counted as
builds that could have run it. The bench is now the builds wearing a jewel of the size on screen
(any size, on the All chip), it is printed beside the numbers, and the bar under a figure is that
figure rather than a share of the leader.

This fails when the rule is undone — a denominator back to every sampled build, a percentage taken
from an object instead of the bench, a bar scaled to the leader, or a caption quietly dropped from
either surface.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src" / "ForeverExiled.App"
CORE = ROOT / "src" / "ForeverExiled.Core"
ANALYZER = CORE / "Analysis" / "MetaAnalyzer.cs"
PROFILE = CORE / "Models" / "MetaAnalysis.cs"
ITEMS = APP / "ViewModels" / "DisplayItems.cs"
CLUSTERS = APP / "ViewModels" / "MainViewModel.Clusters.cs"
META = APP / "ViewModels" / "MainViewModel.Meta.cs"
CLUSTER_VIEW = APP / "Views" / "ClusterView.xaml"
PANEL_VIEW = APP / "Views" / "PanelView.xaml"
PREVIEW = ROOT / "preview" / "atrium.js"
PREVIEW_MODEL = ROOT / "preview" / "model.js"

failures: list[str] = []


def fail(message: str) -> None:
    failures.append(message)


def main() -> int:
    analyzer = ANALYZER.read_text(encoding="utf-8")
    profile = PROFILE.read_text(encoding="utf-8")
    items = ITEMS.read_text(encoding="utf-8")
    clusters = CLUSTERS.read_text(encoding="utf-8")
    meta = META.read_text(encoding="utf-8")
    cluster_view = CLUSTER_VIEW.read_text(encoding="utf-8")
    panel_view = PANEL_VIEW.read_text(encoding="utf-8")
    preview = PREVIEW.read_text(encoding="utf-8")
    preview_model = PREVIEW_MODEL.read_text(encoding="utf-8")

    # ── Core: one bench per size, handed to the builders ────────────────────────────────────────
    if "private static Dictionary<ClusterSize, int> CountAdopters(" not in analyzer:
        fail("Analysis/MetaAnalyzer.cs: no CountAdopters — nothing computes the builds that run a "
             "jewel of each size")
    if "BuildCombos(builds, ClusterSize.Medium, adopters[ClusterSize.Medium]" not in analyzer:
        fail("Analysis/MetaAnalyzer.cs: the per-skill medium list is not measured against the builds "
             "that run a medium jewel — it is back to the whole sample")
    if "BuildCombos(characters, ClusterSize.Medium, adopters[ClusterSize.Medium]" not in analyzer:
        fail("Analysis/MetaAnalyzer.cs: the league's medium list is not measured against its own bench")
    if "BuildNotableStats(IReadOnlyList<CharacterSnapshot> builds)" in analyzer:
        fail("Analysis/MetaAnalyzer.cs: BuildNotableStats has no adopters map, so its shares are of "
             "every sampled build again")
    if "adopters.TryGetValue(pair.Value.Size, out var run)" not in analyzer:
        fail("Analysis/MetaAnalyzer.cs: notable shares are not per size")
    if "public int BuildsWithJewels { get; set; }" not in profile:
        fail("Models/MetaAnalysis.cs: the profile does not carry the All chip's bench")
    if "public int BuildsUsing(ClusterSize size)" not in profile:
        fail("Models/MetaAnalysis.cs: the profile does not expose a size's bench")

    # ── app: the figure and the bar are the same number, and it comes from the bench ────────────
    if "maxBuildCount" in items:
        fail("ViewModels/DisplayItems.cs: a card still scales its bar to the leader, so the bar and "
             "the figure beside it answer different questions")
    combo = items[items.find("class ComboItem") :]
    combo = combo[: combo.find("\n/// <summary>")]
    # the muted forms matter as much as the missing ones: `BarPercent = share * 0.9` keeps the phrase
    # and drops the rule, so the argument has to be the bare share, ending the statement
    if not re.search(r"PercentText\s*=\s*DpsFormatter\.Share\(\s*share\s*\)\s*;", combo):
        fail("ViewModels/DisplayItems.cs: the card's share is not printed through Share(), so a card "
             "and a ranking row can spell the same share differently")
    if not re.search(r"BarPercent\s*=\s*share\s*;", combo):
        fail("ViewModels/DisplayItems.cs: the card's bar is not drawn at the share it prints")
    if "combo.PercentOfBuilds" in combo:
        fail("ViewModels/DisplayItems.cs: the card prints the combination's own figure instead of "
             "the one the chip's bench gives it")
    if "var bench = ShowAllSizes" not in clusters or "profile?.BuildsUsing(CurrentSize)" not in clusters:
        fail("ViewModels/MainViewModel.Clusters.cs: RebuildCombos no longer takes its bench from the "
             "builds that ring a jewel of the size on screen")
    if "private int Bench(SkillClusterProfile? profile)" not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: the ranking does not share the list's bench")

    # ── both surfaces say what the shares are of ────────────────────────────────────────────────
    if 'Text="{Binding ComboHintText}"' not in cluster_view:
        fail("Views/ClusterView.xaml: the list header does not print the bench, so 90% reads as a "
             "share of the whole sample")
    if 'Text="{Binding NotablesScopeText}"' not in panel_view:
        fail("Views/PanelView.xaml: the ranking does not say what its shares are of")
    if "PickedComboShareText" not in clusters or 'Text="{Binding PickedComboShareText}"' not in panel_view:
        fail("the picked combination prints a percentage without the population it is a share of — "
             "beside the league's own total that reads as a share of the league")
    if 'class="a-share"' not in preview or ".m-atrium .a-share {" not in (
            ROOT / "preview" / "atrium.css").read_text(encoding="utf-8"):
        fail("preview/atrium.js or atrium.css: the preview's picked card does not print its share "
             "with its bench, so the two surfaces disagree about the panel")
    if 'ToolTipProperties.Text="{Binding ComboHintText}"' not in cluster_view:
        fail("Views/ClusterView.xaml: the bench line does not repeat itself in a tooltip, so a window "
             "too narrow for it leaves nothing to read")
    if "function benchLineHtml()" not in preview or '<p class="a-bench">' not in preview:
        fail("preview/atrium.js: the bench has no line of its own under the header")
    if ".m-atrium .a-bench {" not in (ROOT / "preview" / "atrium.css").read_text(encoding="utf-8"):
        fail("preview/atrium.css: the bench line has no rule, so it inherits the kicker's tracking and "
             "reads as part of the header")
    if 'ToolTipProperties.Text="{Binding PercentCaption}"' not in cluster_view:
        fail("Views/ClusterView.xaml: a card's share does not explain itself when pointed at")
    if "function benchSentence()" not in preview or "benchSentence()" not in preview.split(
            "function benchSentence()", 1)[1]:
        fail("preview/atrium.js: the preview does not print the bench the app prints")
    if "a-scope" not in preview:
        fail("preview/atrium.js: the preview's ranking lost the line saying what it is of")
    if "function shareOf(combo)" not in preview:
        fail("preview/atrium.js: the preview's cards do not use the chip's bench")
    if "function adoptersBySize(builds)" not in preview_model:
        fail("preview/model.js: the model does not compute the per-size bench, so it disagrees with "
             "the app about every share")
    if "notablesBench" in preview:
        fail("preview/atrium.js: the ranking has a second bench of its own — a panel must print one "
             "denominator")

    # ── the whole-gem card: all sizes, its own bench, and a select that says Cluster ────────────
    if "MOST USED NOTABLES (ALL {profile.Skill.ToUpperInvariant()} BUILDS)" not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: the second ranking no longer names the gem it covers")
    if "BuildNotableRows(profile.Notables, gemBench," not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: the whole-gem ranking no longer takes the profile's "
             "notables — it is either size-filtered or gone")
    if "var gemBench = profile?.BuildsWithJewels ?? 0;" not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: the whole-gem ranking does not divide by the builds "
             "wearing a cluster jewel")
    if "SyncNotableRows(\n            AllNotables," not in meta:
        fail("ViewModels/MainViewModel.Meta.cs: nothing fills AllNotables, so the second card is empty")
    if 'BindableLayout.ItemsSource="{Binding AllNotables}"' not in panel_view:
        fail("Views/PanelView.xaml: the second ranking is not bound, so the card never draws")
    if 'SelectedItem="{Binding PassiveKind}"' not in panel_view:
        fail("Views/PanelView.xaml: the passives card has no selector")
    if 'new[] { "Cluster" }' not in (APP / "ViewModels" / "MainViewModel.cs").read_text(encoding="utf-8"):
        fail("ViewModels/MainViewModel.cs: the selector offers something the snapshot cannot fill — "
             "cluster jewel notables are the only kind indexed")
    if "function passiveKindHtml()" not in preview or 'class="a-passkind"' not in preview:
        fail("preview/atrium.js: the preview's passives card has no selector")
    if "function allNotablesHtml()" not in preview:
        fail("preview/atrium.js: the preview has no whole-gem ranking")
    if ".m-atrium .a-passkind {" not in (ROOT / "preview" / "atrium.css").read_text(encoding="utf-8"):
        fail("preview/atrium.css: the selector has no rule, so it draws as the browser's own control")

    if failures:
        print(f"\n{len(failures)} problem(s):")
        for problem in failures:
            print("  " + problem)
        return 1

    print("shares: every figure is of the builds that run a jewel of that size, and both surfaces "
          "say so")
    return 0


if __name__ == "__main__":
    sys.exit(main())
