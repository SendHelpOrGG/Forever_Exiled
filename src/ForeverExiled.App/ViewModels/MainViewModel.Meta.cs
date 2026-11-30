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

        // One row per notable. The list is keyed by size as well as name — the same notable can be
        // rolled on a large and on a medium jewel — but the row prints name / bar / share and has
        // nowhere to say which, so two lines reading "Wicked Pall 54%" looked like a rendering
        // fault. The stronger entry is the one kept, and its tooltip names the size. The card
        // scrolls, so it can still carry more of the trend without growing.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fresh = new List<LeaderItem>();

        foreach (var notable in rows)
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
            // The row is one line: name, bar, share — the study's 54px/36px columns leave room for
            // nothing else. The pool a notable rolls from and its weight are a sentence, and in that
            // 36px column they ran off the card as "Dagger", "Armou", "Elemer", every row clipped
            // mid-word; the sentence is the row's tooltip now, titled the way the preview titles its
            // rows (name · size · builds) with the weight appended when the tables know one. The bar
            // is drawn at the same share (designs.js `--p:${pc}%`): a bar scaled to the leader beside
            // a figure that is not would be two answers to one question.
            // One bench for the whole panel, the same one the cards above it use: on All the rows
            // come from three sizes, and a list where each row is a share of a different population
            // reads as a fault. `notable.Percent` is the row's own size's share; this is the chip's.
            var share = bench > 0 ? Math.Clamp(notable.Count * 100d / bench, 0, 100) : 0;
            var builds = bench > 0
                ? ShowAllSizes
                    ? $"{notable.Count} of {bench} builds wearing a cluster jewel"
                    : $"{notable.Count} of {bench} builds wearing a {CurrentSize.ToLabel().ToLowerInvariant()} jewel"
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

        // The panel keeps its rows, the way the card list does: a row is a name, a bar and two
        // figures, so re-pointing the fourteen already on screen is cheaper than throwing them away
        // and building fourteen more — and it is what every skill pick and size chip would do.
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i < TopNotables.Count)
            {
                var row = fresh[i];
                TopNotables[i].Apply(row.Name, row.ValueText, row.DetailText, row.BarPercent, row.AccentColor, row.Image);
            }
            else
            {
                TopNotables.Add(fresh[i]);
            }
        }

        while (TopNotables.Count > fresh.Count)
        {
            TopNotables.RemoveAt(TopNotables.Count - 1);
        }

        HasTopNotables = TopNotables.Count > 0;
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
        var maxCombo = global.TopCombos.Count > 0 ? global.TopCombos[0].BuildCount : 0;
        var comboRank = 1;
        var rows = global.TopCombos
            .Where(combo => ShowUniqueJewels || !combo.IsUnique)
            .Take(6)
            .Select(combo => new ComboItem(
                combo, comboRank++, global.CharactersSampled, maxCombo, showSkills: true, SelectCraftCombo))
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
