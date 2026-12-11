using System.Collections.ObjectModel;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>Meta overview: league-wide statistic cards, notables and the crafting card.</summary>
public partial class MainViewModel
{
    /// <summary>
    /// The notables ranking, scoped to the skill on screen: what that skill's own builds put on
    /// their cluster jewels, with this skill's sample as the denominator. It used to be the
    /// league-wide list under a panel about one gem, so the rows named notables no build of this
    /// skill runs — a second, unrelated page inside the panel. No skill selected falls back to the
    /// league list, and a skill with no cluster data shows no ranking at all rather than someone
    /// else's.
    /// </summary>
    private void RebuildTopNotables()
    {
        // This runs on the Cluster Jewels screen, not on a pane of it: the inspector panel that holds
        // the ranking is the screen's right-hand column and is up whichever pane is showing. Gating it
        // on the Meta pane left the panel with a header and nothing under it. It is cheap to run
        // because the rows are pooled — fourteen re-pointed, none built (see the loop at the foot).
        var profile = SelectedSkill is null ? null : _analysis.FindProfile(SelectedSkill.Stat.Name);
        var ranked = profile is not null
            ? profile.Notables
            : SelectedSkill is null ? _analysis.Global.TopNotables : new List<NotableStat>();

        // and it follows the size chips the way the list does: Medium prints what the skill's builds
        // roll on medium jewels, All folds the three sizes together. A medium-only ranking under a
        // Large panel was the same mistake one level down.
        var size = ShowAllSizes ? (ClusterSize?)null : CurrentSize;
        var rows = size is null ? ranked : ranked.Where(n => n.Size == size).ToList();

        // What the shares below are of: the builds wearing a jewel of the size on screen, so the
        // ranking and the list above it answer with the same bench. Said out loud under the caption,
        // because a 40% beside a league total of 4,195 reads as a share of the league otherwise.
        var scope = ShowAllSizes ? "cluster jewel" : CurrentSize.ToLabel().ToLowerInvariant() + " cluster jewel";
        var bench = Bench(profile);
        NotablesScopeText = bench > 0
            ? $"of the {bench} build{(bench == 1 ? string.Empty : "s")} wearing a {scope}"
            : string.Empty;

        // One row per notable, over the chip's bench — see BuildNotableRows.
        var phrase = ShowAllSizes
            ? "wearing a cluster jewel"
            : "wearing a " + CurrentSize.ToLabel().ToLowerInvariant() + " jewel";
        SyncNotableRows(TopNotables, BuildNotableRows(rows, bench, phrase));
        HasTopNotables = TopNotables.Count > 0;

        // ── the whole-gem ranking, under it ───────────────────────────────────────────────────────
        // the passives card the design study borrows from poe.ninja, cluster tab: what the gem's builds
        // wear, counted over every one of them rather than over the handful this app opens. The ranking above answers
        // "what do they roll on a medium jewel"; this one answers "what do they run", and the size
        // chips narrow it the same way — to the notables whose base can roll on that size — so the
        // two cards no longer disagree about which chip is on.
        //
        // Its bench is the gem's whole ladder, because that is what the site divides by and there is
        // no size-split of its counts to divide by instead. Only when the site publishes nothing for a
        // skill does the card fall back to the sample, and then it says so: the scope line under it
        // always names the bench the shares are of.
        var ladder = SelectedSkill?.Stat.LadderNotables ?? new List<LadderNotable>();
        var ladderBuilds = SelectedSkill?.Stat.LadderBuilds ?? 0;
        var onLadder = ladder.Count > 0 && ladderBuilds > 0;

        AllNotablesTitle = profile is null
            ? string.Empty
            : $"MOST USED NOTABLES (ALL {profile.Skill.ToUpperInvariant()} BUILDS)";

        if (onLadder)
        {
            var gemRows = new List<NotableStat>();
            foreach (var row in ladder)
            {
                var sizes = NotableWeights.SizesFor(row.Name);
                if (size is not null && sizes.Length > 0 && Array.IndexOf(sizes, size.Value.ToString()) < 0)
                {
                    continue;
                }

                gemRows.Add(new NotableStat
                {
                    Name = row.Name,
                    Count = row.Count,
                    Size = size ?? NotableSizeOf(sizes),
                });
            }

            // counts read page by page are of the builds that were opened, not of the ladder: the
            // sentence names the ladder, the tooltip counts what was read, and the share is of the
            // builds actually looked at so a row can never read 100% off a bench it never filled
            var readBuilds = SelectedSkill?.Stat.LadderReadBuilds ?? 0;

            // the snapshot's own version, or the live one when the snapshot's was retired before
            // anyone clicked the gem - the counts now come from pages read today either way
            var onLive = readBuilds > 0
                         || (SelectedSkill is { } picked
                             && picked.Stat.LadderVersion.Length > 0
                             && _snapshot.SnapshotVersion.Length > 0
                             && !string.Equals(picked.Stat.LadderVersion, _snapshot.SnapshotVersion, StringComparison.Ordinal));

            AllNotablesScopeText = onLive
                ? $"of the {ladderBuilds} build{(ladderBuilds == 1 ? string.Empty : "s")} this gem has on the live ladder"
                  + (readBuilds > 0 ? $" · {readBuilds} read" : string.Empty)
                : $"of the {ladderBuilds} build{(ladderBuilds == 1 ? string.Empty : "s")} this gem has on the ladder";

            SyncNotableRows(AllNotables, readBuilds > 0
                ? BuildNotableRows(gemRows, readBuilds, $"of {readBuilds} builds read")
                : BuildNotableRows(gemRows, ladderBuilds, "on this gem's ladder"));
        }
        else
        {
            var gemBench = Bench(profile);
            var gemRows = profile is null
                ? new List<NotableStat>()
                : size is null ? profile.Notables : profile.Notables.Where(n => n.Size == size).ToList();

            // the fallback says "sampled" where the ladder says nothing: the two cards otherwise print
            // the same sentence over benches of 17 and 1,437, and the smaller one read as a mistake
            AllNotablesScopeText = gemBench > 0
                ? ShowAllSizes
                    ? $"of the {gemBench} sampled build{(gemBench == 1 ? string.Empty : "s")} wearing a cluster jewel"
                    : $"of the {gemBench} sampled build{(gemBench == 1 ? string.Empty : "s")} wearing a " + CurrentSize.ToLabel().ToLowerInvariant() + " jewel"
                : string.Empty;
            SyncNotableRows(
                AllNotables,
                profile is null
                    ? new List<LeaderItem>()
                    : BuildNotableRows(gemRows, gemBench, "in this gem's sample"));
        }

        HasAllNotables = AllNotables.Count > 0;
        Trace($"notables: {(profile is null ? "no gem" : profile.Skill)} chip={size?.ToString() ?? "all"} " +
              $"ladder={onLadder} ladderRows={ladder.Count} shown={AllNotables.Count} " +
              $"ladderBuilds={ladderBuilds} sampleBench={Bench(profile)} :: \"{AllNotablesScopeText}\"");
    }

    /// <summary>
    /// Turns a ranked list of notables into rows: one per notable name, the stronger size winning (the
    /// list is keyed by size as well as name, and the row prints name / bar / share with nowhere to
    /// say which, so two lines reading "Wicked Pall 54%" looked like a rendering fault). The figure is
    /// the row's own count over the bench it is handed, and the tooltip counts it out — name · size ·
    /// builds — with the pool and weight appended when the tables know them. The bar is drawn at the
    /// same share (`--p:${pc}%` in the study): a bar scaled to the leader beside a figure that is not
    /// would be two answers to one question.
    /// </summary>
    private static List<LeaderItem> BuildNotableRows(
        IReadOnlyList<NotableStat> source,
        int bench,
        string phrase)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fresh = new List<LeaderItem>();

        foreach (var notable in source)
        {
            // the cap counts the rows being built, not the rows on screen: the collection still holds
            // the last render's fourteen, and reading those stopped the loop at once and then trimmed
            // the list to nothing — a panel with a header and no data under it
            if (fresh.Count >= 14 || !seen.Add(notable.Name))
            {
                continue;
            }

            var pool = NotableWeights.BestPoolFor(notable.Name, notable.Size.ToString());
            var weight = NotableWeights.WeightFor(notable.Name, pool);
            // One bench for the whole panel: `notable.Percent` is the row's own size's share, this is
            // the bench the card above it uses, so a panel never mixes populations.
            var share = bench > 0 ? Math.Clamp(notable.Count * 100d / bench, 0, 100) : 0;
            var builds = bench > 0
                ? $"{notable.Count} of {bench} builds {phrase}"
                : notable.Count == 1 ? "1 build" : notable.Count + " builds";
            var detail = $"{notable.Name} · {notable.Size} · {builds}";
            if (weight > 0)
            {
                detail += $" · {NotableWeights.PoolLabel(pool)} pool · weight {weight:N0}";
            }

            fresh.Add(new LeaderItem(
                notable.Name,
                DpsFormatter.Share(share),
                detail,
                share,
                Palette.ForClusterSize(notable.Size),
                Palette.ImageForClusterSize(notable.Size)));
        }

        return fresh;
    }

    /// <summary>
    /// The panel keeps its rows, the way the card list does: a row is a name, a bar and two figures,
    /// so re-pointing the fourteen already on screen is cheaper than throwing them away and building
    /// fourteen more — and it is what every skill pick and size chip would do.
    /// </summary>
    private static void SyncNotableRows(ObservableCollection<LeaderItem> target, List<LeaderItem> fresh)
    {
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i < target.Count)
            {
                var row = fresh[i];
                target[i].Apply(row.Name, row.ValueText, row.DetailText, row.BarPercent, row.AccentColor, row.Image);
            }
            else
            {
                target.Add(fresh[i]);
            }
        }

        while (target.Count > fresh.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>
    /// The builds the ranking's shares are of: the ones wearing a jewel of the size on screen, which
    /// is the same bench the combination list uses. A build with no medium jewel in it never had the
    /// chance to run a medium notable, so it is not in the denominator.
    /// </summary>
    private int Bench(SkillClusterProfile? profile)
    {
        if (profile is not null)
        {
            return ShowAllSizes ? profile.BuildsWithJewels : profile.BuildsUsing(CurrentSize);
        }

        return ShowAllSizes
            ? _analysis.Global.BuildsWithJewels
            : _analysis.Global.SizeMix.FirstOrDefault(share => share.Size == CurrentSize)?.Count ?? 0;
    }

    /// <summary>
    /// The size a per-name row shows for a notable that arrived without one. A per-notable count says
    /// how many builds run a notable, never which size the jewel was, so the row takes the first size
    /// its pools can roll on — the order the mod tables list them in, Largest first. It only decides
    /// the tint of the bar and the word in the tooltip; the figure is the same either way.
    /// </summary>
    private static ClusterSize NotableSizeOf(string[] sizes) =>
        sizes.Length > 0 && Enum.TryParse<ClusterSize>(sizes[0], ignoreCase: true, out var parsed)
            ? parsed
            : ClusterSize.Medium;

    private void RebuildMetaView()
    {
        var global = _analysis.Global;

        StatCards.Clear();
        StatCards.Add(new StatCardItem(
            "\uE716",
            "LEAGUE BUILDS",
            DpsFormatter.Count(global.TotalBuildsInLeague),
            IsSampleData
                ? "generated demo — not the live ladder"
                : _snapshot.LeagueName.Length > 0 ? _snapshot.LeagueName + " ladder" : string.Empty,
            ThemeManager.ColorOf("Accent")));

        StatCards.Add(new StatCardItem(
            "\uE8FD",
            "SKILLS TRACKED",
            global.SkillsTracked.ToString(),
            "above " + DpsFormatter.Percent(_settings.MinPopularityPercent) + " popularity",
            Palette.Cold));

        StatCards.Add(new StatCardItem(
            "\uE721",
            "BUILDS SAMPLED",
            DpsFormatter.Count(global.CharactersSampled),
            global.JewelsCatalogued > 0
                ? DpsFormatter.Count(global.JewelsCatalogued) + " cluster jewels"
                : "no jewels yet",
            Palette.Chaos));

        StatCards.Add(new StatCardItem(
            string.Empty,
            "COMBINATIONS",
            global.CombosFound.ToString(),
            _snapshot.IsSample ? "sample dataset" : "from live characters",
            Palette.Fire,
            "cluster_medium.png"));

        // ---- notables, for the skill on screen
        RebuildTopNotables();

        // ---- popular combinations, each tap pricing it in the crafting card
        // These cards fold large and medium together, so their share is of the builds wearing a
        // cluster jewel of any size: one bench for the list, the same one the cluster screen's All
        // chip uses. Measuring each card against its own size would put two populations in one
        // column, and the card has nowhere to say which one it is.
        var jewelBench = global.BuildsWithJewels;
        var comboCaption = jewelBench > 0
            ? $"of the {jewelBench} build{(jewelBench == 1 ? string.Empty : "s")} wearing a cluster jewel"
            : "of the builds wearing a cluster jewel";
        var comboRank = 1;
        var rows = global.TopCombos
            .Where(combo => ShowUniqueJewels || !combo.IsUnique)
            .Take(6)
            .Select(combo => new ComboItem(
                combo, comboRank++, jewelBench, comboCaption, showSkills: true, SelectCraftCombo))
            .ToList();

        TopCombos = rows;

        // the meta tab shows the crafting card, so something has to be priced: default to the
        // most popular combination until the user picks one
        if (CraftRoutes.Count == 0)
        {
            SelectCraftCombo(rows.FirstOrDefault());
        }
        else
        {
            // keep the accent on the row whose combination the card is still pricing
            foreach (var row in rows)
            {
                row.IsCrafted = ReferenceEquals(row.Combo, _craftedCombo);
            }
        }

        // ---- cluster lab side rail
        // a hidden unique cannot be the headline: it would name a jewel the lists refuse to show
        var leader = global.TopCombos.FirstOrDefault(combo => ShowUniqueJewels || !combo.IsUnique)
                     ?? global.LeaderCombo;
        GlobalLeaderLabel = leader is not null ? leader.Size.ToLabel() + " · " + leader.Label : "No data yet";
        GlobalLeaderValue = leader is not null ? DpsFormatter.Percent(leader.PercentOfBuilds) : "–";
        GlobalLeaderCaption = leader is not null
            ? $"{leader.BuildCount} builds  ·  {DpsFormatter.Format(leader.AverageDps)} avg DPS"
            : "sample a skill to populate";

        GlobalLeaderBuild = leader is not null && leader.TopBuildName.Length > 0
            ? $"{leader.TopBuildName}  ·  {leader.TopBuildClass}"
            : string.Empty;

        CoveragePercent = global.CoveragePercent;
        CoverageProgress = Math.Clamp(global.CoveragePercent / 100d, 0, 1);
        CoverageText = Math.Round(global.CoveragePercent) + "% of tracked skills analysed";
        SampledBuildsText = DpsFormatter.Count(global.CharactersSampled);
        JewelsText = DpsFormatter.Count(global.JewelsCatalogued);
        CombosText = global.CombosFound.ToString();
    }
}
