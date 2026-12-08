using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// One row on the Watcher's Eyes screen: a set of aura modifiers, the builds wearing a jewel that
/// carries exactly that set, the share of the eye-wearers it is, and the best build behind it.
///
/// It is the cluster card's shape - rank, what the item is, a bar, a share and a character - because
/// the question is the same one, "what are the good builds actually running", asked of a unique
/// jewel instead of a rolled base. The one thing it prints that a cluster card cannot is the
/// modifier lines themselves: a cluster jewel's notables fit in a chip row, and a Watcher's Eye's
/// modifiers are sentences that have to be read.
/// </summary>
public sealed partial class EyeComboItem : ObservableObject
{
    public EyeComboItem(WatcherEyeCombo combo, int rank, int denominator, string percentCaption)
    {
        Combo = combo;
        Apply(combo, rank, denominator, percentCaption);
    }

    public WatcherEyeCombo Combo { get; private set; }

    public string RankText { get; private set; } = string.Empty;

    /// <summary>The auras the jewel's modifiers are conditional on, in one line.</summary>
    public string AurasText { get; private set; } = string.Empty;

    public bool HasAuras => AurasText.Length > 0;

    /// <summary>The modifier lines, roll taken out - "#% increased Attack Speed while affected by Haste".</summary>
    public IReadOnlyList<string> ModLines { get; private set; } = Array.Empty<string>();

    public bool HasModLines => ModLines.Count > 0;

    /// <summary>True for a jewel carrying nothing but the three implicits a Watcher's Eye always has.</summary>
    public bool IsResourceOnly => ModLines.Count == 0;

    public string PercentText { get; private set; } = string.Empty;

    public string PercentCaption { get; private set; } = string.Empty;

    public string BuildsText { get; private set; } = string.Empty;

    public string AverageDpsText { get; private set; } = string.Empty;

    public string GearText { get; private set; } = string.Empty;

    public string TopBuildText { get; private set; } = string.Empty;

    public string TopBuildMeta { get; private set; } = string.Empty;

    public string SkillsText { get; private set; } = string.Empty;

    public bool HasSkills => SkillsText.Length > 0;

    public double BarPercent { get; private set; }

    public bool IsLeader { get; private set; }

    public void Apply(WatcherEyeCombo combo, int rank, int denominator, string percentCaption)
    {
        Combo = combo;
        RankText = rank.ToString("00");
        AurasText = string.Join(" · ", combo.Auras);
        ModLines = combo.Mods.ToList();
        PercentText = DpsFormatter.Share(denominator > 0 ? combo.BuildCount * 100d / denominator : 0);
        PercentCaption = percentCaption;
        BuildsText = combo.BuildCount + (combo.BuildCount == 1 ? " build" : " builds");
        AverageDpsText = DpsFormatter.FormatWithUnit(combo.AverageDps);

        // the jewel's own line: what the item is worth reading for, how big it was, how many builds
        var itemLevel = combo.Representative?.ItemLevel is int level and > 0 ? "iLvl " + level : string.Empty;
        GearText = string.Join(" · ", new[]
        {
            itemLevel,
            combo.Mods.Count + (combo.Mods.Count == 1 ? " modifier" : " modifiers"),
            combo.BuildCount + (combo.BuildCount == 1 ? " build" : " builds"),
        }.Where(part => part.Length > 0));

        TopBuildText = combo.TopBuildName;
        TopBuildMeta = combo.TopBuildClass.Length == 0
            ? string.Empty
            : combo.TopBuildLevel > 0
                ? combo.TopBuildClass.ToUpperInvariant() + " · LVL " + combo.TopBuildLevel
                : combo.TopBuildClass.ToUpperInvariant();
        SkillsText = string.Join("  ·  ", combo.Skills);
        // the bar is the figure beside it, never a share of the leader
        BarPercent = denominator > 0 ? Math.Clamp(combo.BuildCount * 100d / denominator, 0, 100) : 0;
        IsLeader = rank == 1;

        // every binding the row publishes, told what moved: a pooled row is re-pointed at another
        // set of modifiers on each census, and a property left out here would keep showing the
        // previous jewel's text under the new jewel's bar
        OnPropertyChanged(nameof(RankText));
        OnPropertyChanged(nameof(AurasText));
        OnPropertyChanged(nameof(HasAuras));
        OnPropertyChanged(nameof(ModLines));
        OnPropertyChanged(nameof(HasModLines));
        OnPropertyChanged(nameof(IsResourceOnly));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(PercentCaption));
        OnPropertyChanged(nameof(BuildsText));
        OnPropertyChanged(nameof(AverageDpsText));
        OnPropertyChanged(nameof(GearText));
        OnPropertyChanged(nameof(TopBuildText));
        OnPropertyChanged(nameof(TopBuildMeta));
        OnPropertyChanged(nameof(SkillsText));
        OnPropertyChanged(nameof(HasSkills));
        OnPropertyChanged(nameof(BarPercent));
        OnPropertyChanged(nameof(IsLeader));
    }
}

/// <summary>
/// One gem in the eye tab's second pane: the pick on its rail, with the coverage its row on the
/// census carries. Two numbers, because the only honest thing to put beside a gem is how many of
/// its builds were opened and how many of those wear a jewel.
/// </summary>
public sealed partial class EyeGemItem : ObservableObject
{
    private readonly Action<EyeGemItem> _onPicked;

    public EyeGemItem(string name, string countText, Action<EyeGemItem> onPicked)
    {
        _onPicked = onPicked;
        Command = new RelayCommand(() => _onPicked(this));
        Apply(name, countText, false);
    }

    public string Name { get; private set; } = string.Empty;

    /// <summary>"12/13" - builds of this gem wearing one, of the builds of it that were read.</summary>
    public string CountText { get; private set; } = string.Empty;

    public bool IsSelected { get; private set; }

    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;

    public RelayCommand Command { get; }

    public void Apply(string name, string countText, bool picked)
    {
        if (Name != name)
        {
            Name = name;
            OnPropertyChanged(nameof(Name));
        }

        if (CountText != countText)
        {
            CountText = countText;
            OnPropertyChanged(nameof(CountText));
        }

        if (IsSelected != picked)
        {
            IsSelected = picked;
            OnPropertyChanged(nameof(IsSelected));
        }
    }
}

/// <summary>
/// One character in the eye tab's gem pane: who it is, what the ladder says it scores, and the
/// Watcher's Eye it wears - carried whole in <see cref="DetailText"/>, which the row shows on hover.
///
/// The hover text is the jewel, not a summary of it: every modifier line as the tooltip printed it,
/// implicits included, because "which eye is this build running" is a question about the item and
/// the three implicits are part of the item. The row's own line names only the auras, which is what
/// a reader scanning twenty characters can compare.
/// </summary>
public sealed partial class EyeBuildItem : ObservableObject
{
    public string Name { get; private set; } = string.Empty;

    /// <summary>"DEADEYE · LVL 98" - under the name, or empty when the ladder row said nothing.</summary>
    public string MetaText { get; private set; } = string.Empty;

    /// <summary>The ladder's DPS for this build, abbreviated the way the rest of the app prints it.</summary>
    public string DpsText { get; private set; } = string.Empty;

    /// <summary>"Malevolence · Vitality", "implicits only", or "no Watcher's Eye".</summary>
    public string EyeText { get; private set; } = string.Empty;

    /// <summary>The jewel block, one line per modifier - what the pointer shows.</summary>
    public string DetailText { get; private set; } = string.Empty;

    public bool HasEye { get; private set; }

    /// <summary>False for a page the census has not looked at: not "wears none", "not looked".</summary>
    public bool WasRead { get; private set; }

    public void Apply(CharacterSnapshot build)
    {
        Name = build.Name;
        DpsText = build.Dps > 0 ? DpsFormatter.FormatWithUnit(build.Dps) : string.Empty;
        MetaText = build.ClassName.Length == 0
            ? string.Empty
            : build.Level > 0
                ? build.ClassName.ToUpperInvariant() + " · LVL " + build.Level
                : build.ClassName.ToUpperInvariant();
        WasRead = build.WatcherEyesRead;
        HasEye = build.WatcherEyes.Count > 0;

        if (!WasRead)
        {
            EyeText = "not read yet";
            DetailText = $"{build.Name} · its character page has not been read for items yet. " +
                "Press READ EYES to open it.";
        }
        else if (!HasEye)
        {
            EyeText = "no Watcher's Eye";
            DetailText = $"{build.Name} · no Watcher's Eye in this build.";
        }
        else
        {
            var auras = build.WatcherEyes.SelectMany(eye => eye.Auras)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var rolled = build.WatcherEyes.Sum(eye => eye.RankedCount);

            EyeText = auras.Count > 0
                ? string.Join(" · ", auras)
                : "implicits only";
            EyeText += rolled > 0
                ? $"  ·  {rolled} modifier{(rolled == 1 ? string.Empty : "s")}"
                : string.Empty;

            DetailText = string.Join("\n\n", build.WatcherEyes.Select(EyeBlock));
        }

        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(DpsText));
        OnPropertyChanged(nameof(EyeText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(HasEye));
        OnPropertyChanged(nameof(WasRead));
    }

    /// <summary>
    /// One jewel as its tooltip reads: the name and item level, then every modifier line - the three
    /// implicits first, as the game prints them, then the rolls the build took the jewel for.
    /// </summary>
    private static string EyeBlock(WatcherEye eye)
    {
        var head = new List<string> { eye.ItemName };
        if (eye.ItemLevel is int level and > 0)
        {
            head.Add("iLvl " + level);
        }

        head.Add(eye.RankedCount + (eye.RankedCount == 1 ? " modifier" : " modifiers"));
        if (eye.Corrupted)
        {
            head.Add("corrupted");
        }

        return string.Join(" · ", head) + "\n" + string.Join("\n", eye.Mods.Select(mod => mod.Text));
    }
}
