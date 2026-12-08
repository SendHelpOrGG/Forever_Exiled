using CommunityToolkit.Mvvm.ComponentModel;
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
