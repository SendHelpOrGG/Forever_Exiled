using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Analysis;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// The sidebar's destinations. The cluster jewel screens are one tab with three panes inside
/// it, so Lab/Meta/Ladder are not tabs of their own any more.
/// </summary>
public enum AppTab
{
    ClusterJewels,
    WatchersEyes,
    RareItems,
    Flasks,
    Economy,
    Settings,
}

/// <summary>The three views inside the Cluster Jewels tab.</summary>
public enum ClusterPane
{
    Lab,
    Meta,
    Ladder,
}

/// <summary>A sidebar navigation tile.</summary>
public sealed partial class NavItem : ObservableObject
{
    public NavItem(string glyph, string image, string caption, AppTab tab, Action<AppTab> onSelected, string badge = "")
    {
        Glyph = glyph;
        Image = image;
        Caption = caption;
        Tab = tab;
        Badge = badge;
        Command = new RelayCommand(() => onSelected(tab));
    }

    public string Glyph { get; }

    public string Image { get; }

    public bool HasImage => Image.Length > 0;

    public bool HasGlyph => Glyph.Length > 0;

    public string Caption { get; }

    /// <summary>A short marker beside the caption — "SOON" for the screens still to be built.</summary>
    public string Badge { get; }

    public bool HasBadge => Badge.Length > 0;

    /// <summary>True for the one pill the study sets off from the rest with a hairline — Settings.</summary>
    public bool HasSeparator { get; set; }

    public AppTab Tab { get; }

    public RelayCommand Command { get; }

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>
    /// The pointer, as state rather than as a behaviour: a pill that answers the pointer has to move
    /// its label as well as its fill, and two triggers on one element need an order they can agree on.
    /// </summary>
    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;
}

/// <summary>Generic segmented-control pill (cluster size, sort mode, sample depth...).</summary>
public sealed partial class PillItem : ObservableObject
{
    public PillItem(string key, string label, string countText, Action<PillItem> onSelected)
    {
        Key = key;
        Label = label;
        _countText = countText;
        Command = new RelayCommand(() => onSelected(this));
        // only the cluster-size pills carry item art
        SizeImage = Enum.TryParse<ClusterSize>(key, ignoreCase: true, out var size)
            ? Palette.ImageForClusterSize(size)
            : string.Empty;
    }

    public string Key { get; }

    public string SizeImage { get; }

    public bool HasSizeImage => SizeImage.Length > 0;

    public string Label { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    private string _countText = string.Empty;

    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;

    public bool HasCount => CountText.Length > 0;

    public RelayCommand Command { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class ChipItem
{
    public ChipItem(string label) => Label = label;

    public string Label { get; }
}

/// <summary>
/// A mod tag as a coloured chip. The hue comes from Theming/TagColors (generated from the
/// same palette the preview uses), so fire is orange, cold is blue, life is red and the
/// chips say at a glance which families a combination lives in.
/// </summary>
public sealed class TagChipItem
{
    public TagChipItem(string tag)
    {
        Tag = tag;
        Label = tag.Replace('_', ' ');
        TextColor = TagColors.TextColorFor(tag);
        TintColor = TagColors.TintColorFor(tag);
        BorderColor = TagColors.BorderColorFor(tag);
    }

    public string Tag { get; }

    public string Label { get; }

    public Color TextColor { get; }

    public Color TintColor { get; }

    public Color BorderColor { get; }

    /// <summary>The union of the notables' tags, in the order they first appear.</summary>
    public static IReadOnlyList<TagChipItem> ForNotables(IEnumerable<string> notables)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chips = new List<TagChipItem>();

        foreach (var notable in notables)
        {
            foreach (var tag in NotableWeights.TagsFor(notable))
            {
                if (seen.Add(tag))
                {
                    chips.Add(new TagChipItem(tag));
                }
            }
        }

        return chips;
    }
}

/// <summary>One row of the main-skill rail.</summary>
public sealed partial class SkillCardItem : ObservableObject
{
    public SkillCardItem(
        SkillStat stat,
        int rank,
        SkillClusterProfile? profile,
        double maxPeakDps,
        Action<SkillCardItem> onSelected)
    {
        Stat = stat;
        Rank = rank;
        Profile = profile;
        Command = new RelayCommand(() => onSelected(this));

        AccentColor = Palette.ForDamageType(stat.DamageType);
        DpsBarPercent = maxPeakDps > 0 ? stat.PeakDps * 100d / maxPeakDps : 0;

        if (stat.TopClass.Length > 0)
        {
            var share = stat.TopClassPercent > 0.5 ? " · " + DpsFormatter.Percent(stat.TopClassPercent, 0) : string.Empty;
            ClassText = stat.TopClass + share;
        }
        else
        {
            ClassText = "–";
        }

        ClassImage = Palette.ImageForAscendancy(stat.TopClass);
        GemImage = GemArt.ImageFor(stat.Name);
    }

    public SkillStat Stat { get; }

    public SkillClusterProfile? Profile { get; }

    public int Rank { get; }

    public RelayCommand Command { get; }

    public string Name => Stat.Name;

    public string RankText => Rank.ToString("00");

    /// <summary>
    /// The best build's DPS, which is the number the site's DPS column shows and the one
    /// "by DPS" orders by. An average over a page of builds is not comparable to it.
    /// </summary>
    public string DpsText => DpsFormatter.Format(Stat.PeakDps);

    /// <summary>The same page of builds averaged - a fairer idea of what the skill usually does.</summary>
    public string AverageDpsText => DpsFormatter.Format(Stat.AverageDps);

    public bool HasAverage => Stat.AverageDps > 0;

    public string DpsCaption => Stat.TopBuilds.Count == 0
        ? "not graded"
        : Stat.HasBorrowedDps
            ? "peak DPS · borrowed from " + Stat.DpsFromSkill
            : "peak DPS";

    public string PopText => DpsFormatter.Percent(Stat.PopularityPercent);

    /// <summary>
    /// The gem's ladder count, from the page when the page has been read for it. The snapshot's own
    /// count belongs to a ladder the site has already replaced, and quoting it in the header beside a
    /// card that quotes the page is two numbers for one thing.
    /// </summary>
    public string BuildsText =>
        DpsFormatter.Count(Stat.LadderBuilds > 0 ? Stat.LadderBuilds : Stat.BuildCount) + " builds";

    public string ClassText { get; }

    public string ClassImage { get; }

    public bool HasClassImage => ClassImage.Length > 0;

    public string GemImage { get; }

    public bool HasGemImage => GemImage.Length > 0;

    public string DamageType => Stat.DamageType;

    public double Popularity => Stat.PopularityPercent;

    public double DpsBarPercent { get; }

    public Color AccentColor { get; }

    public bool HasClusterData => Profile is { SampledBuilds: > 0 };

    public string SampleBadge => Profile is { SampledBuilds: > 0 } profile
        ? profile.SampledBuilds + " sampled"
        : string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A ranked cluster-jewel combination card.</summary>
public sealed partial class ComboItem : ObservableObject
{
    public ComboItem(ClusterCombo combo, int rank, int denominator, string percentCaption, bool showSkills, Action<ComboItem>? onSelected = null)
    {
        Command = new RelayCommand(() => onSelected?.Invoke(this));
        Apply(combo, rank, denominator, percentCaption, showSkills);
    }

    /// <summary>
    /// Every property a row publishes, read off the type once. Pooling re-writes a dozen of them at a
    /// time (see Apply), and a list kept by hand would go stale the first time a property was added
    /// without anyone remembering this file. The item card is left out: it is built on first hover
    /// from the combination, so reading it here would build one for every row on every render.
    /// </summary>
    private static readonly PropertyInfo[] Published = typeof(ComboItem)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.CanRead && property.Name != nameof(ItemCard))
        .ToArray();

    /// <summary>
    /// Re-points a row at another combination. The list keeps its items between renders, so a size
    /// chip or a new gem re-writes the rows that are already on screen instead of asking the stack
    /// to destroy every card view and build it again — a card is a border, a grid, two images, eight
    /// labels and two chip rows, and thirteen of them thrown away and rebuilt is the hitch felt when
    /// a fat size tab opens. The bindings are told what moved rather than everything (see Announce).
    /// </summary>
    public void Apply(ClusterCombo combo, int rank, int denominator, string percentCaption, bool showSkills)
    {
        var before = Snapshot();
        Combo = combo;
        Rank = rank;
        RankText = rank.ToString("00");
        Label = combo.Label;
        // The share is of the builds that run a jewel of this size, not of every sampled build: the
        // denominator arrives from the view model, which is the only place that knows which chip is
        // on. Share() is the app's one way of printing a share, the same rule the panel's ranking
        // uses, so a card and a row can no longer spell 2-in-19 two different ways.
        var share = denominator > 0 ? combo.BuildCount * 100d / denominator : 0;
        PercentText = DpsFormatter.Share(share);
        PercentCaption = percentCaption;
        BuildsText = combo.BuildCount + (combo.BuildCount == 1 ? " build" : " builds");
        AverageDpsText = DpsFormatter.FormatWithUnit(combo.AverageDps);
        PeakDpsText = DpsFormatter.Format(combo.PeakDps);
        GrantText = combo.GrantType;
        PassivesText = combo.PassivesLabel;
        EffectText = combo.EffectPercent > 0 ? combo.EffectPercent + "% effect" : string.Empty;
        HasEffect = combo.EffectPercent > 0;
        TopBuildText = combo.TopBuildName;
        TopBuildClassText = combo.TopBuildClass;
        TopBuildClassImage = Palette.ImageForAscendancy(combo.TopBuildClass);

        // The study's character chip reads "class · lvl N" in caps. Uppercased here because the
        // app has no text-transform and the face is the caps one. Both halves come from the
        // combination: that is the only object the card and the meta list share.
        TopBuildMeta = combo.TopBuildClass.Length == 0
            ? string.Empty
            : combo.TopBuildLevel > 0
                ? combo.TopBuildClass.ToUpperInvariant() + " · LVL " + combo.TopBuildLevel
                : combo.TopBuildClass.ToUpperInvariant();
        SkillsText = showSkills ? string.Join("  ·  ", combo.Skills) : string.Empty;
        ShowSkills = showSkills && combo.Skills.Count > 0;
        // the bar is the number beside it, the way the study draws it: a bar scaled to the leader
        // under a figure that is not was two answers to one question
        BarPercent = share;
        AccentColor = Palette.ForClusterSize(combo.Size);

        // the jewel's own art, one rule for the card and the chip: Voices and Megalomaniac are items
        // before they are "combinations", and a base medium plate beside the name Megalomaniac is
        // exactly the thing that made the item card look like a rolled jewel
        SizeImage = Palette.ImageForJewel(combo.Size, combo.Representative?.ItemName);
        IconImage = SizeImage;
        HasIcon = IconImage.Length > 0;
        IsLeader = rank == 1;
        IsUnique = combo.IsUnique;

        // the study writes three lines under the name: the cluster's own modifier (azure), the
        // jewel's gear line (faint), and the bar. These are those lines.
        ModLine = combo.GrantType.Length > 0 && combo.EffectPercent > 0
            ? combo.GrantType + " · " + combo.EffectPercent + "% effect"
            : combo.GrantType.Length > 0 ? combo.GrantType : EffectText;
        HasModLine = ModLine.Length > 0;
        // the gear line leads with the jewel's item level, as the study's does. The size it used to
        // print is already said three times over — the plate beside the name, the tab the card sits
        // under, the tint of its bar — while the level is the one thing a crafter reads the line for:
        // it is what decides which pools the base can roll.
        var itemLevel = combo.Representative?.ItemLevel is int level and > 0 ? "iLvl " + level : string.Empty;
        GearText = string.Join(" · ", new[]
        {
            itemLevel,
            combo.PassivesLabel,
            combo.BuildCount + (combo.BuildCount == 1 ? " build" : " builds"),
        }.Where(part => part.Length > 0));

        // a pooled row may be re-pointed at another jewel, so the card built for the old one goes
        _itemCard = null;

        // Keeping the list when the notables are the ones the row already prints means the chip row
        // is not rebuilt: a nested layout rebuilt per card was the other half of the per-click cost.
        var chips = combo.Notables.Count > 0
            ? combo.Notables.Select(n => new ChipItem(n)).ToList()
            : new List<ChipItem> { new(combo.Label) };
        if (!chips.Select(chip => chip.Label).SequenceEqual(Chips.Select(chip => chip.Label)))
        {
            Chips = chips;
        }

        var tags = TagChipItem.ForNotables(combo.Notables);
        if (!tags.Select(tag => tag.Label).SequenceEqual(Tags.Select(tag => tag.Label)))
        {
            Tags = tags;
        }

        // a pooled row may arrive still lit by the combination it showed a moment ago
        IsHovered = false;

        Announce(before);
    }

    private object?[] Snapshot()
    {
        var values = new object?[Published.Length];
        for (var i = 0; i < Published.Length; i++)
        {
            values[i] = Published[i].GetValue(this);
        }

        return values;
    }

    /// <summary>
    /// Tells the bindings what actually moved. Announcing all of them would re-set the card's two
    /// art bindings on every click, and a Windows image source set again is the file read and decoded
    /// again — ten cards of that is most of what the pooling was meant to save.
    /// </summary>
    private void Announce(object?[] before)
    {
        var after = Snapshot();
        for (var i = 0; i < Published.Length; i++)
        {
            if (!Equals(before[i], after[i]))
            {
                OnPropertyChanged(Published[i].Name);
            }
        }
    }

    public ClusterCombo Combo { get; private set; } = null!;

    /// <summary>
    /// True while the pointer is over this row. The hover lives here rather than in a behaviour
    /// because the crafted row has a look of its own: two triggers on one Border need an order, and
    /// a behaviour restoring a colour on the way out would win over the selection.
    /// </summary>
    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void HoverRow() => IsHovered = true;

    [RelayCommand]
    private void LeaveRow() => IsHovered = false;

    /// <summary>True for Voices and Megalomaniac: uniques, not rollable combinations.</summary>
    public bool IsUnique { get; private set; }

    /// <summary>The cluster's own modifier line — what the jewel grants — in the modifier hue.</summary>
    public string ModLine { get; private set; } = string.Empty;

    public bool HasModLine { get; private set; }

    /// <summary>"Large · 5 passives · 12 builds" — the jewel's gear line under the modifier.</summary>
    public string GearText { get; private set; } = string.Empty;

    public int Rank { get; private set; }

    public string RankText { get; private set; } = string.Empty;

    public string Label { get; private set; } = string.Empty;

    public string PercentText { get; private set; } = string.Empty;

    public string PercentCaption { get; private set; } = string.Empty;

    public string BuildsText { get; private set; } = string.Empty;

    public string AverageDpsText { get; private set; } = string.Empty;

    public string PeakDpsText { get; private set; } = string.Empty;

    public string GrantText { get; private set; } = string.Empty;

    public bool HasGrant => GrantText.Length > 0;

    public string PassivesText { get; private set; } = string.Empty;

    public string EffectText { get; private set; } = string.Empty;

    public bool HasEffect { get; private set; }

    public string TopBuildText { get; private set; } = string.Empty;

    public bool HasTopBuild => TopBuildText.Length > 0;

    public string TopBuildClassText { get; private set; } = string.Empty;

    public string TopBuildClassImage { get; private set; } = string.Empty;

    public bool HasTopBuildClassImage => TopBuildClassImage.Length > 0;

    /// <summary>"SLAYER · LVL 97" — the faint caps line beside the character's name.</summary>
    public string TopBuildMeta { get; private set; } = string.Empty;

    public string SkillsText { get; private set; } = string.Empty;

    public bool ShowSkills { get; private set; }

    public double BarPercent { get; private set; }

    public Color AccentColor { get; private set; } = Colors.Transparent;

    public string SizeImage { get; private set; } = string.Empty;

    /// <summary>The icon on the unique-jewel chip: the jewel's own art when it has any.</summary>
    public string IconImage { get; private set; } = string.Empty;

    public bool HasIcon { get; private set; }

    public bool IsLeader { get; private set; }

    public RelayCommand Command { get; }

    /// <summary>The mod tags the combination's notables are gated by, coloured.</summary>
    public IReadOnlyList<TagChipItem> Tags { get; private set; } = new List<TagChipItem>();

    public bool HasTags => Tags.Count > 0;

    /// <summary>The combination the crafting card is currently priced for.</summary>
    [ObservableProperty]
    private bool _isCrafted;

    private JewelCard? _itemCard;

    /// <summary>
    /// The jewel as poe.ninja prints it on hover - name over base type in the gold band, then
    /// the mods as coloured lines. Built on first hover: a list rebuild creates a dozen of
    /// these rows, and none of them needs a card until one is actually pointed at.
    /// </summary>
    public JewelCard ItemCard => _itemCard ??= JewelCard.For(Combo);

    public List<ChipItem> Chips { get; private set; } = new();
}

/// <summary>A build row (ladder table / highest DPS lists).</summary>
public sealed class BuildItem
{
    private const string PoeNinjaRoot = "https://poe.ninja/";

    public BuildItem(BuildRef build, int rank, string leagueSlug = "")
    {
        RankValue = rank;
        DpsValue = build.Dps;
        ClusterValue = build.ClusterJewelCount;
        RankText = rank.ToString("00");
        Name = build.Name.Length > 0 ? build.Name : build.Account;
        ClassText = build.ClassName.Length > 0 ? build.ClassName : "–";
        ClassImage = Palette.ImageForAscendancy(build.ClassName);
        GemImage = GemArt.ImageFor(build.MainSkill);
        SkillText = build.MainSkill.Length > 0 ? build.MainSkill : "–";
        DpsText = DpsFormatter.Format(build.Dps);
        LevelText = build.Level > 0 ? build.Level.ToString() : "–";
        ClusterText = build.ClusterJewelCount > 0 ? build.ClusterJewelCount.ToString() : "–";
        SourceText = build.Sampled ? "sampled" : "top-DPS pick";
        IsSampled = build.Sampled;
        AccentColor = Palette.ForDamageType(DamageTypes.Classify(build.MainSkill));

        // the same page the site's own table links each row to
        PageUrl = build.Account.Length > 0 && build.Name.Length > 0 && leagueSlug.Length > 0
            ? PoeNinjaRoot + CharacterPageScraper.PagePath(leagueSlug, build.Account, build.Name)
            : string.Empty;

        OpenPageCommand = new AsyncRelayCommand(OpenPageAsync);
    }

    public string RankText { get; }

    public string Name { get; }

    public string ClassText { get; }

    public string ClassImage { get; }

    public bool HasClassImage => ClassImage.Length > 0;

    public string GemImage { get; }

    public bool HasGemImage => GemImage.Length > 0;

    public string SkillText { get; }

    public string DpsText { get; }

    public string LevelText { get; }

    public string ClusterText { get; }

    /// <summary>The ladder position, so a column sort can still show where a build really ranks.</summary>
    public int RankValue { get; }

    public double DpsValue { get; }

    public int ClusterValue { get; }

    /// <summary>"sampled" once the character sheet was read, else "top-DPS pick".</summary>
    public string SourceText { get; }

    public bool IsSampled { get; }

    public Color AccentColor { get; }

    /// <summary>This character's page on poe.ninja, empty when the row carries no account.</summary>
    public string PageUrl { get; }

    public bool HasPage => PageUrl.Length > 0;

    public IAsyncRelayCommand OpenPageCommand { get; }

    private async Task OpenPageAsync()
    {
        if (PageUrl.Length == 0)
        {
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new Uri(PageUrl)).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // no browser, no handler, or the shell refused: the row is still readable, and a
            // failing link must never take the view down with it
        }
    }
}

/// <summary>A headline metric tile.</summary>
public sealed class StatCardItem
{
    public StatCardItem(string glyph, string caption, string value, string hint, Color accent, string image = "")
    {
        Glyph = glyph;
        Caption = caption;
        Value = value;
        Hint = hint;
        AccentColor = accent;
        Image = image;
    }

    public string Glyph { get; }

    public string Image { get; }

    public bool HasImage => Image.Length > 0;

    public string Caption { get; }

    public string Value { get; }

    public string Hint { get; }

    public bool HasHint => Hint.Length > 0;

    public Color AccentColor { get; }
}

/// <summary>A compact ranked row (meta leaders, notable frequency).</summary>
public sealed class LeaderItem : ObservableObject
{
    public LeaderItem(string name, string valueText, string detailText, double barPercent, Color accent, string image)
        => Apply(name, valueText, detailText, barPercent, accent, image);

    /// <summary>
    /// Re-points a pooled row. The ranking is rebuilt on every pick and every size chip, and its rows
    /// live in a panel that is on screen half the time; replacing the objects made the panel throw
    /// fourteen rows away and build fourteen again for a change of a few strings.
    /// </summary>
    public void Apply(string name, string valueText, string detailText, double barPercent, Color accent, string image)
    {
        if (Name != name)
        {
            Name = name;
            OnPropertyChanged(nameof(Name));
        }

        if (ValueText != valueText)
        {
            ValueText = valueText;
            OnPropertyChanged(nameof(ValueText));
        }

        if (DetailText != detailText)
        {
            DetailText = detailText;
            OnPropertyChanged(nameof(DetailText));
        }

        if (BarPercent != barPercent)
        {
            BarPercent = barPercent;
            OnPropertyChanged(nameof(BarPercent));
        }

        if (AccentColor != accent)
        {
            AccentColor = accent;
            OnPropertyChanged(nameof(AccentColor));
        }

        if (Image != image)
        {
            Image = image;
            HasImage = image.Length > 0;
            OnPropertyChanged(nameof(Image));
            OnPropertyChanged(nameof(HasImage));
        }
    }

    public string Name { get; private set; } = string.Empty;

    /// <summary>The figure at the end of the row, in the column the study gives the share — a few
    /// characters wide, so it has to be a number and nothing else.</summary>
    public string ValueText { get; private set; } = string.Empty;

    /// <summary>What would not fit on the line: the builds behind the share, the pool the notable
    /// rolls from and its weight. It is the row's tooltip rather than a second line, because the
    /// study draws one line per notable and the panel is 316px wide.</summary>
    public string DetailText { get; private set; } = string.Empty;

    public double BarPercent { get; private set; }

    public Color AccentColor { get; private set; } = Colors.Transparent;

    public string Image { get; private set; } = string.Empty;

    public bool HasImage { get; private set; }
}

/// <summary>
/// One entry in the appearance picker: the palette's name, the phrase the study gives it, and the
/// first five colours it is built from, which is enough to recognise a palette without applying it.
/// The stroke follows the selection and, when selected, takes the palette's own accent — so the
/// active swatch is doing the advertising rather than a separate "selected" colour.
/// </summary>
public sealed partial class ThemeOptionItem : ObservableObject
{
    private static Color RestingStroke => ThemeCatalog.Hairline;

    public ThemeOptionItem(ThemeTokens tokens, Action<ThemeOptionItem> onSelected)
    {
        Key = tokens.Id;
        Label = tokens.Label;
        Tag = tokens.Tag;
        Accent = Color.FromArgb(tokens.Accent);
        // the seven colours the study shows for a palette, generated into ThemeSwatches.g.cs so the
        // tile here and the tile in the browser preview cannot drift apart
        FieldColors = ThemeSwatches.Of(tokens.Id).Select(Color.FromArgb).ToArray();
        Command = new RelayCommand(() => onSelected(this));
    }

    public string Key { get; }

    public string Label { get; }

    public string Tag { get; }

    /// <summary>The palette's accent, shown as the swatch bar's third chip and as the selected stroke.</summary>
    public Color Accent { get; }

    /// <summary>Field, panel, chrome, its light, notables, modifiers, gold — the seven a palette reads by.</summary>
    public IReadOnlyList<Color> FieldColors { get; }

    public Color Field0 => FieldColors[0];

    public Color Field1 => FieldColors[1];

    public Color Field2 => FieldColors[2];

    public Color Field3 => FieldColors[3];

    public Color Field4 => FieldColors[4];

    public Color Field5 => FieldColors[5];

    public Color Field6 => FieldColors[6];

    public RelayCommand Command { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrokeColor))]
    [NotifyPropertyChangedFor(nameof(StrokeWidth))]
    private bool _isSelected;

    public Color StrokeColor => IsSelected ? Accent : RestingStroke;

    public double StrokeWidth => IsSelected ? 1.6 : 1;

    [ObservableProperty]
    private bool _isHovered;

    [RelayCommand]
    private void Hover() => IsHovered = true;

    [RelayCommand]
    private void Leave() => IsHovered = false;
}

/// <summary>
/// One ascendancy's share of a skill's builds — a chip in the row under the skill title.
/// The study prints up to three, best first, and the hover carries the sentence that makes
/// the percentage mean something ("Slayer · 34% of this skill's builds").
/// </summary>
public sealed class SkillClassChip
{
    public SkillClassChip(ClassShare share)
    {
        Name = share.Name;
        Image = Palette.ImageForAscendancy(share.Name);
        // the preview's rule, exactly (`DpsFormatter.Share`), so the hover cannot say 8% in one app
        // and 8.0% in the other
        PercentText = DpsFormatter.Share(share.Percent);
        Tooltip = Name + " · " + PercentText + " of this skill's builds";
    }

    public string Name { get; }

    public string Image { get; }

    public bool HasImage => Image.Length > 0;

    public string PercentText { get; }

    public string Tooltip { get; }

    /// <summary>
    /// What the chip prints: the class alone, as the study does (designs.css `.a-cls`). The share
    /// belongs in the hover, where it has room for the sentence that explains it.
    /// </summary>
    public string Text => Name;
}
