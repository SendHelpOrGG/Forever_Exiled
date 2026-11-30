using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;

namespace ForeverExiled.App.ViewModels;

/// <summary>Cluster Lab: skill rail, cluster-size selector and combination cards.</summary>
public partial class MainViewModel
{
    private string _sortMode = "Dps";

    /// <summary>Rebuilds the full skill rail from the current analysis, preserving selection.</summary>
    private void RebuildSkillRail(string? preferredName)
    {
        var ordered = string.Equals(_sortMode, "Popularity", StringComparison.Ordinal)
            ? _analysis.Skills
                .OrderByDescending(s => s.PopularityPercent)
                .ThenByDescending(s => s.PeakDps)
                .ToList()
            : _analysis.Skills
                .OrderByDescending(s => s.PeakDps)
                .ThenByDescending(s => s.AverageDps)
                .ThenByDescending(s => s.BuildCount)
                .ToList();

        var maxDps = ordered.Count > 0 ? ordered.Max(s => s.PeakDps) : 0;

        _allSkillCards = ordered
            .Select((stat, index) => new SkillCardItem(
                stat, index + 1, _analysis.FindProfile(stat.Name), maxDps, SelectSkill))
            .ToList();

        ApplySkillFilter(preferredName);
    }

    private static bool ReferenceMatches(SkillCardItem card, SkillCardItem? other) =>
        other is not null && ReferenceEquals(card, other);

    private void ApplySkillFilter(string? preferredName)
    {
        var query = (SearchText ?? string.Empty).Trim();

        var filtered = query.Length == 0
            ? _allSkillCards.ToList()
            : _allSkillCards
                .Where(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || c.ClassText.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || c.DamageType.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        Skills = filtered;

        var target = filtered.FirstOrDefault(c => string.Equals(c.Name, preferredName, StringComparison.OrdinalIgnoreCase))
                     ?? filtered.FirstOrDefault(c => c.IsSelected)
                     ?? filtered.FirstOrDefault();

        // every gem, the chosen one first: the picker is the only way to another skill, so it cannot
        // be a top-eight. The row wraps under the panel the way it always did; the tiles and the art
        // inside them are the study's (34px tile, 26px fit art), which is what fixed the cropping.
        var picks = new List<SkillCardItem>();
        if (target is not null)
        {
            picks.Add(target);
        }

        picks.AddRange(filtered.Where(card => !ReferenceMatches(card, target)));
        PickSkills = picks;

        if (target is not null)
        {
            // typing in the filter re-applies the same selection on every keystroke; rebuilding
            // the combination cards and their prices for an unchanged skill is pure waste
            if (ReferenceEquals(target, SelectedSkill) && HasCombos)
            {
                foreach (var item in _allSkillCards)
                {
                    item.IsSelected = ReferenceEquals(item, target);
                }
            }
            else
            {
                SelectSkill(target);
            }
        }
        else
        {
            ClearSelection();
        }
    }

    partial void OnSearchTextChanged(string value) => ApplySkillFilter(SelectedSkill?.Stat.Name);

    public void SelectSkill(SkillCardItem skill)
    {
        if (skill is null)
        {
            return;
        }

        Trace($"select: {skill.Name}, {skill.Stat.BuildCount} ladder builds, " +
              $"{skill.Stat.LadderNotables.Count} census notables over {skill.Stat.LadderBuilds} builds " +
              $"(version {(skill.Stat.LadderVersion.Length > 0 ? skill.Stat.LadderVersion : "none")})");

        foreach (var item in _allSkillCards)
        {
            item.IsSelected = ReferenceEquals(item, skill);
        }

        SelectedSkill = skill;
        SelectedSkillName = skill.Name;
        // up to three classes, ordered by the share of this skill's builds each one takes
        SelectedSkillClassChips = skill.Stat.Classes
            .Where(share => share.Name.Length > 0)
            .Take(3)
            .Select(share => new SkillClassChip(share))
            .ToList();
        SelectedSkillGemImage = skill.GemImage;
        HasSelectedSkillGemImage = skill.HasGemImage;
        SelectedSkillPopularity = skill.PopText;
        SelectedSkillBuilds = skill.BuildsText;
        SelectedSkillAverageDps = DpsFormatter.Format(skill.Stat.AverageDps);
        SelectedSkillPeakDps = DpsFormatter.Format(skill.Stat.PeakDps);
        SelectedSkillAccent = skill.AccentColor;
        SelectedSkillTags = GemTags.Line(skill.Name);

        // The byline is the study's, and so is its case: "Cold damage · Cold · Spell · Duration"
        // (designs.js: `${D.skill.damage} damage · ${tags.join(' · ')}`). It is sentence case there,
        // not the all-caps of a section label — the app uppercased it, which made the damage word
        // read as a stray tag left over from the line this one replaced. A gem the table does not
        // know shows the damage type alone rather than an empty tail.
        var damage = skill.Stat.DamageType;
        SelectedSkillSubLine = SelectedSkillTags.Length > 0
            ? $"{damage} damage · {SelectedSkillTags}"
            : $"{damage} damage";

        var profile = _analysis.FindProfile(skill.Name);

        // numerator and denominator come from the same set - the skill's tracked top builds -
        // so the pair can never read "52 of 40" again
        var total = skill.Stat.TopBuilds.Count;
        var sampled = profile?.SampledBuilds ?? 0;
        var rankWord = _snapshot.LadderDpsMissing ? "ladder-order builds" : "top-DPS builds";
        SelectedSkillSampleText = sampled > 0
            ? total > 0
                ? $"{sampled} of {total} {rankWord} sampled"
                : $"{sampled} builds from an earlier sample"
            : total > 0
                ? $"0 of {total} {rankWord} sampled"
                : _snapshot.HasLadderWarning
                    ? "no ladder rows — see the banner"
                    : "no ladder rows";

        CanAnalyze = !IsSampleData && total > 0;
        RebuildCombos();
        // the notables ranking is this skill's, so it moves with the pick
        RebuildTopNotables();
        // and the whole-gem card under it may still be missing the site's counts (see the queue)
        QueueLadderNotables(skill);
    }

    /// <summary>
    /// Asks poe.ninja for this gem's census the first time it is picked, when the snapshot does not
    /// already carry it.
    ///
    /// A snapshot written before the crawler read those counts has none, and a quick sync never asks
    /// per skill at all - in both cases the whole-gem card fell back to dividing the sample, so a gem
    /// with 1,437 builds read "17 of 17". The number is one search away and it is the same request
    /// the grading pass makes, so it is fetched here instead of asking the reader to sync a whole
    /// league again for a card. Cached in the snapshot once it arrives; the demo never asks, because
    /// a synthetic snapshot has nothing live to ask about.
    /// </summary>
    private void QueueLadderNotables(SkillCardItem card)
    {
        if (IsSampleData)
        {
            Trace($"census: {card.Name} skipped - demo data");
            return;
        }

        if (card.Stat.HasLadderNotables)
        {
            Trace($"census: {card.Name} skipped - the snapshot already carries it");
            return;
        }

        if (!_ladderAsked.Add(card.Name))
        {
            Trace($"census: {card.Name} skipped - already asked this session");
            return;
        }

        Trace($"census: {card.Name} queued");

        _ = LoadLadderNotablesAsync(card);
    }

    /// <summary>
    /// The league to ask against: the live catalogue when it has been read, and the snapshot's own
    /// identity when it has not. A cached snapshot already knows its league, its overview name and the
    /// version it was written against, which is all a search needs — waiting for the league list to
    /// arrive before the card can fill was a request that quietly never happened on a cold start.
    /// </summary>
    private LeagueInfo? LeagueForRequests()
    {
        if (_currentLeague is not null)
        {
            return _currentLeague;
        }

        if (string.IsNullOrWhiteSpace(_snapshot.SnapshotVersion))
        {
            return null;
        }

        return new LeagueInfo
        {
            Name = _snapshot.LeagueName,
            Url = _snapshot.LeagueUrl,
            SnapshotName = _snapshot.SnapshotName,
            Version = _snapshot.SnapshotVersion,
            Type = "exp",
        };
    }

    private async Task LoadLadderNotablesAsync(SkillCardItem card)
    {
        var league = LeagueForRequests();
        if (league is null)
        {
            Trace($"census: {card.Name} has no league to ask against");
            StatusMessage =
                $"{card.Name}: this snapshot does not record the league version poe.ninja counts " +
                "against, so its notables card has to stay on the sample.";
            return;
        }

        try
        {
            var filled = await _sync
                .ReadSkillNotablesAsync(_snapshot, league, card.Name, CancellationToken.None)
                .ConfigureAwait(true);
            Trace($"census: {card.Name} {(filled ? "filled from the ladder" : "stayed on the sample")}");

            if (!filled)
            {
                // the card cannot fix this on its own: either the site sent no per-notable counts for
                // this gem or it sent them in a shape this app does not read yet, and only the response
                // can say which. What it held is written beside the snapshot as a text report
                StatusMessage =
                    $"{card.Name}: neither the site's page nor the search API carries a notable " +
                    "ranking this app recognises, so the card stays on the sample. SETTINGS ▸ DATA " +
                    "FOLDER ▸ OPEN ▸ diagnostics has the report and the page.";
                return;
            }

            if (string.Equals(SelectedSkill?.Name, card.Name, StringComparison.OrdinalIgnoreCase))
            {
                RebuildTopNotables();
            }
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException or JsonException)
        {
            // a card is not worth an error banner: the ranking above it is still right, the fallback
            // under it still names its bench, and the next pick will try again
            BusyDetail = $"ladder notables for {card.Name}: {ex.Message}";
            _ladderAsked.Remove(card.Name);
        }
    }

    private void ClearSelection()
    {
        SelectedSkill = null;
        SelectedSkillName = "No match";
        SelectedSkillClassChips = Array.Empty<SkillClassChip>();
        SelectedSkillGemImage = string.Empty;
        HasSelectedSkillGemImage = false;
        SelectedSkillPopularity = "–";
        SelectedSkillBuilds = string.Empty;
        SelectedSkillAverageDps = "–";
        SelectedSkillPeakDps = "–";
        SelectedSkillSampleText = string.Empty;
        SelectedSkillTags = string.Empty;
        SelectedSkillSubLine = string.Empty;
        CanAnalyze = false;
        Combos.Clear();
        SelectCraftCombo(null);
        HasCombos = false;
        ShowComboEmptyState = true;
        ComboEmptyTitle = "Nothing matches that filter";
        ComboEmptyMessage = "Try a different skill, class or damage type.";
        // no skill, so the ranking goes back to the league list rather than the last skill's
        RebuildTopNotables();
    }

    private void RebuildCombos()
    {
        var skill = SelectedSkill;
        var profile = skill is null ? null : _analysis.FindProfile(skill.Stat.Name);
        var combos = (ShowAllSizes && profile is not null
                ? profile.ForSize(ClusterSize.Large)
                    .Concat(profile.ForSize(ClusterSize.Medium))
                    .Concat(profile.ForSize(ClusterSize.Small))
                    .OrderByDescending(combo => combo.BuildCount)
                    .ToList()
                : profile?.ForSize(CurrentSize) ?? new List<ClusterCombo>())
            .Where(combo => ShowUniqueJewels || !combo.IsUnique)
            .ToList();

        RefreshSizePills(profile);

        var sample = profile?.SampledBuilds ?? 0;
        var cards = combos.Take(10).ToList();

        // The bench every share on this screen is measured against: the builds that run a jewel of
        // the size being shown (or, on All, of any size). A build with no medium jewel in it could
        // not have run a medium combination, so it does not belong in that denominator — counting it
        // turned five players who all run the same jewel into 10% each.
        var bench = ShowAllSizes
            ? profile?.BuildsWithJewels ?? 0
            : profile?.BuildsUsing(CurrentSize) ?? 0;
        var scope = ShowAllSizes ? "cluster jewel" : CurrentSize.ToLabel().ToLowerInvariant() + " cluster jewel";
        var caption = bench > 0
            ? $"of the {bench} sampled build{(bench == 1 ? string.Empty : "s")} wearing a {scope}"
            : "of the sampled builds";

        // Pooled rather than replaced: the rows that are already on screen are re-pointed at the new
        // combinations, so the stack keeps its card views instead of destroying and rebuilding one
        // per row. A shorter list drops its tail; only a longer one builds anything.
        SyncRows(Combos, cards, bench, caption, ranked: true);
        SyncRows(UniqueCombos, combos.Where(combo => combo.IsUnique).ToList(), bench, caption, ranked: false);

        RefreshUniqueEmptyState(profile);

        // the first combination is priced until another one is picked — the row on screen, not a
        // fresh object, so the lit card and the priced jewel are the same combination
        SelectCraftCombo(Combos.FirstOrDefault());

        HasCombos = Combos.Count > 0;
        ShowComboEmptyState = !HasCombos;

        var sizeLabel = ShowAllSizes ? "All" : CurrentSize.ToLabel();
        var sizeWord = ShowAllSizes ? "cluster sizes" : "combinations";
        ComboHeaderText = HasCombos
            ? $"{sizeLabel} {sizeWord}"
            : $"{sizeLabel} clusters";

        // How many (build, combination) pairs this list is made of. More than the bench means some
        // build wears more than one jewel of the size, and that is why the shares can add up past
        // 100%: a card counts the builds running its combination, and a build with two large jewels
        // is in two rows. Summing the column as if it partitioned the bench is what made 68 + 47 +
        // 5.3 + 5.3 + 5.3 on a 19-build sample look like a broken total.
        var instances = profile is null
            ? 0
            : ShowAllSizes
                ? profile.Large.Concat(profile.Medium).Concat(profile.Small).Sum(combo => combo.BuildCount)
                : CurrentSize switch
                {
                    ClusterSize.Large => profile.Large.Sum(combo => combo.BuildCount),
                    ClusterSize.Medium => profile.Medium.Sum(combo => combo.BuildCount),
                    ClusterSize.Small => profile.Small.Sum(combo => combo.BuildCount),
                    _ => 0,
                };

        // what the shares are of, in the header where the chips are: without it a 40% reads as a
        // share of the whole sample, and the panel's own footer says 4,195 builds. The last clause
        // is only there when some build actually wears more than one jewel of this size.
        ComboHintText = skill is null || bench == 0
            ? string.Empty
            : $"{bench} of {sample} sampled builds run a {scope}"
              + (instances > bench ? " · a build can wear more than one, so the shares add up past 100%" : string.Empty);

        if (HasCombos)
        {
            return;
        }

        if (skill is null)
        {
            ComboEmptyTitle = "No skill selected";
            ComboEmptyMessage = "Pick a main skill on the left to see the cluster jewels its builds use.";
        }
        else if (IsSampleData)
        {
            ComboEmptyTitle = $"No {sizeLabel} clusters in the sample";
            ComboEmptyMessage = "The bundled sample has no builds running this cluster size for this skill.";
        }
        else if (profile is null || profile.SampledBuilds == 0)
        {
            ComboEmptyTitle = "No character data yet";
            ComboEmptyMessage = "Run Analyze to fetch this skill's top DPS characters and extract their cluster jewels.";
        }
        else
        {
            ComboEmptyTitle = $"No {sizeLabel} cluster jewels";
            ComboEmptyMessage = $"{profile.SampledBuilds} sampled builds run other cluster sizes only.";
        }
    }

    /// <summary>
    /// Re-points the rows already in the list, then adds or drops the difference. A card view is the
    /// expensive half of this screen and the combination behind it is a dozen strings, so the rows
    /// outlive the data: replacing the collection made every card view be destroyed and built again
    /// on each size chip, each gem pick, each swap back and forth.
    /// </summary>
    private void SyncRows(
        ObservableCollection<ComboItem> rows,
        IReadOnlyList<ClusterCombo> combos,
        int denominator,
        string percentCaption,
        bool ranked)
    {
        for (var i = 0; i < combos.Count; i++)
        {
            // uniques carry no rank: they are the row above the ranking, not a place in it
            var rank = ranked ? i + 1 : 0;
            if (i < rows.Count)
            {
                rows[i].Apply(combos[i], rank, denominator, percentCaption, showSkills: false);
            }
            else
            {
                rows.Add(new ComboItem(combos[i], rank, denominator, percentCaption, false, SelectCraftCombo));
            }
        }

        while (rows.Count > combos.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }

    private void RefreshSizePills(SkillClusterProfile? profile)
    {
        foreach (var pill in SizePills)
        {
            if (pill.Key == "All")
            {
                var all = profile is null
                    ? 0
                    : Enum.GetValues<ClusterSize>()
                        .Sum(size => profile.ForSize(size).Count(combo => ShowUniqueJewels || !combo.IsUnique));
                pill.CountText = all > 0 ? all.ToString() : string.Empty;
                pill.IsSelected = ShowAllSizes;
                continue;
            }

            if (!Enum.TryParse<ClusterSize>(pill.Key, ignoreCase: true, out var size))
            {
                continue;
            }

            var count = profile?.ForSize(size).Count(combo => ShowUniqueJewels || !combo.IsUnique) ?? 0;
            pill.CountText = count > 0 ? count.ToString() : string.Empty;
            pill.IsSelected = !ShowAllSizes && size == CurrentSize;
        }
    }

    /// <summary>The combination the crafting card is currently priced for, in either list.</summary>
    private ClusterCombo? _craftedCombo;

    /// <summary>
    /// Priced routes per combination and item level. Switching between combinations recomputed
    /// the same odds from scratch, twice - once for the base's own level, once for an iLvl 86
    /// base - for jewels that were just priced a moment before.
    /// </summary>
    private readonly Dictionary<(ClusterCombo Combo, int Level), IReadOnlyList<CraftRouteItem>> _routeCache = new();

    private IReadOnlyList<CraftRouteItem> RoutesFor(ClusterCombo combo, int level)
    {
        if (_routeCache.TryGetValue((combo, level), out var known))
        {
            return known;
        }

        var routes = level == 0 ? CraftingMath.Routes(combo) : CraftingMath.Routes(combo, level);
        _routeCache[(combo, level)] = routes;
        return routes;
    }

    /// <summary>
    /// The combination the right-hand panel is about: the one that was clicked, or the top-ranked
    /// one until something is. The crafting target and the panel always agree, because both read it.
    /// </summary>
    [ObservableProperty]
    private ComboItem? _pickedCombo;

    /// <summary>
    /// Whether the title row can name a character. The study only prints the chip when a
    /// combination is being shown, and an absent character must leave the row without a chip
    /// rather than with an empty pill.
    /// </summary>
    public bool HasPickedCombo => PickedCombo is not null;

    partial void OnPickedComboChanged(ComboItem? value) => OnPropertyChanged(nameof(HasPickedCombo));

    /// <summary>
    /// The picked combination's share, and the population it is a share of — "90% of the builds
    /// wearing a medium cluster jewel". The panel's only percentage: beside the league's own 4,195 it
    /// read as a share of the league, so it carries its bench in the same breath.
    /// </summary>
    [ObservableProperty]
    private string _pickedComboShareText = string.Empty;

    public bool HasPickedComboShare => PickedComboShareText.Length > 0;

    partial void OnPickedComboShareTextChanged(string value)
        => OnPropertyChanged(nameof(HasPickedComboShare));

    /// <summary>Voices and Megalomaniac — the uniques, kept apart from the rollable combinations.</summary>
    public ObservableCollection<ComboItem> UniqueCombos { get; } = new();

    private void SelectCraftCombo(ComboItem? item)
    {
        _craftedCombo = item?.Combo;
        PickedCombo = item;

        // the figure arrives re-pointed by SyncRows a moment earlier, so it is already the share of
        // the chip's bench; the scope names that bench. Mirrors `scopeSentence()` in the preview.
        var scopeText = ShowAllSizes ? "cluster" : CurrentSize.ToLabel().ToLowerInvariant();
        PickedComboShareText = item is null || item.PercentText.Length == 0
            ? string.Empty
            : $"{item.PercentText} of the builds wearing a {scopeText} jewel";

        foreach (var combo in Combos)
        {
            combo.IsCrafted = ReferenceEquals(combo, item);
        }

        foreach (var combo in TopCombos)
        {
            combo.IsCrafted = ReferenceEquals(combo, item);
        }

        CraftRoutes.Clear();
        CraftTags.Clear();

        if (item is null)
        {
            CraftTargetText = "No combination selected";
            CraftLevelText = string.Empty;
            CraftPoolText = string.Empty;
            CraftEndgameText = string.Empty;
            return;
        }

        foreach (var chip in item.Tags)
        {
            CraftTags.Add(chip);
        }

        var level = CraftingMath.MinimumItemLevel(item.Combo);
        CraftTargetText = item.Label;
        CraftLevelText = $"needs iLvl {level} · priced on an iLvl {level} base";

        var size = item.Combo.Size.ToString();
        var tag = NotableWeights.PoolFor(size, item.Combo.GrantType);
        var prefixTotal = NotableWeights.PoolTotal(tag, size, "Prefix", level);
        var suffixTotal = NotableWeights.PoolTotal(tag, size, "Suffix", level);
        CraftPoolText = prefixTotal + suffixTotal > 0
            ? $"{NotableWeights.PoolLabel(tag)} pool at iLvl {level}: {prefixTotal:N0} prefix / {suffixTotal:N0} suffix weight"
            : string.Empty;

        // an iLvl 86 base rolls a bigger pool, so the same craft is harder - and that is the
        // number every other calculator shows, because that is the base people buy
        const int endgameLevel = 86;
        var endgame = level < endgameLevel ? RoutesFor(item.Combo, endgameLevel) : Array.Empty<CraftRouteItem>();
        // other calculators price an iLvl 84+ base and lead with alt -> regal
        var sameRoute = endgame.FirstOrDefault(route => route.Name == "Alt → Regal") ?? endgame.FirstOrDefault();
        CraftEndgameText = sameRoute is null
            ? string.Empty
            : $"{sameRoute.Name} on an iLvl {endgameLevel} base ≈ {CraftRouteItem.ChaosLabel(sameRoute.Chaos)}";

        foreach (var route in RoutesFor(item.Combo, 0))
        {
            CraftRoutes.Add(route);
        }
    }

    /// <summary>
    /// The unique row is the current size's jewels, so it is regularly empty — a skill whose only
    /// unique is a large jewel has nothing to show at the default medium. A blank line under the
    /// caption read as a panel that had not repainted, and the browser preview said the same thing in
    /// a chip, so both now name the size that is empty and the size that has the jewel. The words are
    /// the preview's words: "none at medium", with the longer sentence in the tooltip.
    /// </summary>
    [ObservableProperty]
    private bool _showUniqueEmpty;

    [ObservableProperty]
    private string _uniqueEmptyText = string.Empty;

    [ObservableProperty]
    private string _uniqueEmptyHint = string.Empty;

    private void RefreshUniqueEmptyState(SkillClusterProfile? profile)
    {
        var empty = ShowUniqueJewels && UniqueCombos.Count == 0;
        ShowUniqueEmpty = empty;

        if (!empty)
        {
            UniqueEmptyText = string.Empty;
            UniqueEmptyHint = string.Empty;
            return;
        }

        if (ShowAllSizes || profile is null)
        {
            UniqueEmptyText = "none sampled";
            UniqueEmptyHint = "no unique cluster jewel in the sample";
            return;
        }

        var size = CurrentSize.ToLabel().ToLowerInvariant();
        var elsewhere = new[] { ClusterSize.Large, ClusterSize.Medium, ClusterSize.Small }
            .Where(other => other != CurrentSize && profile.ForSize(other).Any(combo => combo.IsUnique))
            .Select(other => other.ToLabel().ToLowerInvariant())
            .ToList();

        UniqueEmptyText = $"none at {size}";
        UniqueEmptyHint = $"no unique cluster jewel among this skill's {size} combinations"
            + (elsewhere.Count > 0 ? $" — it runs one at {string.Join(" / ", elsewhere)}" : string.Empty);
    }

    /// <summary>Shows or hides the unique cluster jewels (Voices, Megalomaniac) in the lists.</summary>
    [RelayCommand]
    private void ToggleUniqueJewels() => ShowUniqueJewels = !ShowUniqueJewels;

    /// <summary>
    /// Whether Voices and Megalomaniac are listed. They are the two unique cluster jewels: a
    /// fixed item, not a combination anyone can roll, so they distort a popularity ranking - but
    /// they are what a good number of builds actually wear.
    /// </summary>
    [ObservableProperty]
    private bool _showUniqueJewels = true;

    public string UniquesLabel => ShowUniqueJewels ? "UNIQUES" : "UNIQUES";

    public string UniquesCaption => ShowUniqueJewels
        ? "Voices and Megalomaniac listed"
        : "Voices and Megalomaniac hidden";

    partial void OnShowUniqueJewelsChanged(bool value)
    {
        OnPropertyChanged(nameof(UniquesCaption));

        if (!_initialized)
        {
            return;
        }

        _settings.ShowUniqueJewels = value;
        _store.SaveSettings(_settings);

        RebuildCombos();
        RebuildMetaView();
    }

    private void SelectSizePill(PillItem pill)
    {
        ShowAllSizes = pill.Key == "All";
        if (!ShowAllSizes && !Enum.TryParse<ClusterSize>(pill.Key, ignoreCase: true, out var size))
        {
            return;
        }

        if (!ShowAllSizes)
        {
            CurrentSize = Enum.Parse<ClusterSize>(pill.Key, ignoreCase: true);
        }

        foreach (var item in SizePills)
        {
            item.IsSelected = string.Equals(item.Key, pill.Key, StringComparison.Ordinal);
        }

        RebuildCombos();
        // the notables ranking is per size too, so it moves with the chips
        RebuildTopNotables();
    }

    private void SelectSortPill(PillItem pill)
    {
        _sortMode = pill.Key;
        foreach (var item in SortPills)
        {
            item.IsSelected = string.Equals(item.Key, pill.Key, StringComparison.Ordinal);
        }

        RebuildSkillRail(SelectedSkill?.Stat.Name);
    }

    [RelayCommand]
    private Task AnalyzeSelectedSkillAsync() =>
        AnalyzeSkillInternalAsync(SelectedSkill?.Stat.Name, updateStatus: true);

    private async Task AnalyzeSkillInternalAsync(string? skillName, bool updateStatus)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(skillName))
        {
            return;
        }

        if (_snapshot.IsSample)
        {
            StatusMessage = "The bundled sample snapshot is read-only — sync live data to sample real builds.";
            return;
        }

        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;
        BeginBusy("SAMPLING CHARACTERS", $"Fetching {skillName} builds…");
        ClearError();

        var progress = new Progress<SyncProgress>(OnSyncProgress);

        try
        {
            _snapshot = await _sync
                .SampleSkillAsync(_snapshot, skillName, _settings.SampleDepth, progress, token)
                .ConfigureAwait(true);

            Publish();

            var profile = _analysis.FindProfile(skillName);
            if (_sync.LastSamplingError.Length > 0)
            {
                LastError = $"{skillName}: sampling stopped — {_sync.LastSamplingError}";
                HasError = true;
                StatusMessage = LastError;
            }
            else if (updateStatus)
            {
                StatusMessage = profile is { SampledBuilds: > 0 }
                    ? $"{skillName}: {profile.SampledBuilds} builds sampled, {profile.Large.Count + profile.Medium.Count + profile.Small.Count} combinations found."
                    : $"{skillName}: no cluster jewels found in the sampled builds.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Sampling cancelled.";
        }
        catch (RateLimitedException ex)
        {
            LastError = ex.Message;
            HasError = true;
            StatusMessage = LastError;
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            ReportError("Sampling failed", ex);
        }
        finally
        {
            EndBusy();
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }
}
