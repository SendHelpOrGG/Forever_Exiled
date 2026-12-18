using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace ForeverExiled.App.Theming;

/// <summary>
/// The app's palettes.
///
/// The eleven token sets live in ThemeTokens.g.cs, generated from the design study (and from the
/// app's own green, which stays as the first entry). Everything a theme needs on top of those
/// tokens — the four surfaces, three lines, four type levels, glass, the scrim and the eight
/// gradients — is derived here from the palette itself, so a palette is stated once and the whole
/// surface follows it: a hue change cannot leave a card, a bar or a shadow on the old palette.
///
/// Build() returns a ResourceDictionary holding every key the XAML layer asks for. The keys are
/// colour and brush names only; the layout's styles stay in Themes/Styles.xaml.
/// </summary>
public static partial class ThemeCatalog
{
    /// <summary>
    /// The hairline round a picker tile that is not the active one. Neutral on purpose: it has to
    /// read as "not chosen" against all eleven palettes, so it is white at a low alpha rather than
    /// any palette's line colour.
    /// </summary>
    public static Color Hairline => Colors.White.WithAlpha(0.15f);

    /// <summary>What the app wears until somebody picks another one.</summary>
    public static ThemeTokens Default => Tokens[0];

    public static ThemeTokens? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : Array.Find(Tokens, t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Semantic colours do not move with the palette. A cold skill is cold in every theme, a rare
    /// item is rare, and a failure is a failure — recolouring those would cost the reader a
    /// learned signal for the sake of one screen's hue.
    /// </summary>
    private static readonly Color Cold = Color.FromArgb("#6CB8E8");
    private static readonly Color Fire = Color.FromArgb("#E8794A");
    private static readonly Color Lightning = Color.FromArgb("#E7C55E");
    private static readonly Color Chaos = Color.FromArgb("#A17FE0");
    private static readonly Color Physical = Color.FromArgb("#B6BEC8");
    private static readonly Color Minion = Color.FromArgb("#74C6A2");
    private static readonly Color Success = Color.FromArgb("#3FAE7A");
    private static readonly Color Danger = Color.FromArgb("#E0605E");
    private static readonly Color PoeRare = Color.FromArgb("#FFFF77");
    private static readonly Color PoeMagic = Color.FromArgb("#8888FF");
    private static readonly Color PoeMagicDim = Color.FromArgb("#668888FF");
    private static readonly Color PoeMagicTint = Color.FromArgb("#238888FF");
    private static readonly Color PoeUnique = Color.FromArgb("#AF6025");
    private static readonly Color PoeGem = Color.FromArgb("#1BA29B");

    private static Color Hex(string value) => Color.FromArgb(value);

    /// <summary>k of <paramref name="b"/> over <paramref name="a"/>.</summary>
    private static Color Mix(Color a, Color b, float k) => new(
        a.Red + (b.Red - a.Red) * k,
        a.Green + (b.Green - a.Green) * k,
        a.Blue + (b.Blue - a.Blue) * k,
        a.Alpha + (b.Alpha - a.Alpha) * k);

    /// <summary>Lift a surface toward white without touching its alpha.</summary>
    private static Color Lift(Color c, float k) =>
        Mix(new Color(c.Red, c.Green, c.Blue, 1f), Colors.White, k).WithAlpha(c.Alpha);

    /// <summary>Push a surface toward black without touching its alpha.</summary>
    private static Color Sink(Color c, float k) =>
        Mix(new Color(c.Red, c.Green, c.Blue, 1f), Colors.Black, k).WithAlpha(c.Alpha);

    private static LinearGradientBrush Gradient(
        Point start, Point end, params (Color Color, float Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops)
        {
            brush.GradientStops.Add(new GradientStop(color, offset));
        }

        return brush;
    }

    private static void Put(ResourceDictionary into, string key, object value) => into[key] = value;

    /// <summary>Every key a palette defines. The XAML layer may ask for these and nothing else.</summary>
    public static readonly string[] ColorKeys =
    {
        "BgDeep", "Bg", "Surface", "SurfaceAlt", "SurfaceRaised", "SurfaceSunken",
        "Border", "BorderSoft", "BorderStrong",
        "TextPrimary", "TextSecondary", "TextMuted", "TextFaint",
        "Accent", "AccentSoft", "AccentDeep", "AccentDim", "AccentTint", "AccentInk",
        "AccentEdge", "AccentShadow",
        "Gold", "GoldSoft", "Note", "Mod", "Info",
        "Kicker", "StatPrimary", "StatSecondary", "Percent", "Highlight", "TipTitle", "SelectedStroke",
        "Cold", "Fire", "Lightning", "Chaos", "Physical", "Minion",
        "PoeRare", "PoeMagic", "PoeMagicDim", "PoeMagicTint", "PoeUnique", "PoeGem",
        "Success", "Warning", "Danger",
        "SurfaceGlass", "SurfaceGlassAlt", "StrokeHighlight", "Scrim",
        "GlassHi", "GlassOn", "GlassSel", "Halo", "Glow", "Track",
        "TabFill", "HoverFill", "GhostFill", "SwitchTrack", "Clear",
        "Veil55", "Veil70", "Veil86", "Veil95",
    };

    public static readonly string[] BrushKeys =
    {
        "BgBrush", "BgDeepBrush", "SurfaceBrush", "SurfaceAltBrush", "SurfaceRaisedBrush",
        "SurfaceSunkenBrush", "BorderBrush", "BorderSoftBrush", "BorderStrongBrush",
        "AccentBrush", "AccentDeepBrush", "AccentDimBrush", "AccentTintBrush", "SelectedStrokeBrush",
        "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush",
        "PoeMagicBrush", "PoeMagicTintBrush", "PoeMagicDimBrush",
        "SurfaceGlassBrush", "SurfaceGlassAltBrush",
        // the brush twin of `Clear`: a stroke that has to exist (so a hover can put the study's ring
        // on without the pill changing size) and has to paint nothing at rest
        "ClearBrush",
    };

    public static readonly string[] GradientKeys =
    {
        "CardGradient", "PanelGradient", "PageGradient", "ButtonGradient",
        "PrimaryGradient", "SidebarGradient", "HeaderGradient", "AccentGradient",
        "MeterGradient", "NotableMeterGradient",
        "PlateWash", "PlateNote", "PlateMod", "PlateSide", "PlateHalo", "PlateScrim",
    };

    /// <summary>The whole palette as resources, ready to merge into the application.</summary>
    public static ResourceDictionary Build(ThemeTokens theme)
    {
        var dict = new ResourceDictionary();

        var bg = Hex(theme.Bg);
        var panel = Hex(theme.Panel);
        var line = Hex(theme.Line);
        var line2 = Hex(theme.Line2);
        var accent = Hex(theme.Accent);
        var accentSoft = Hex(theme.AccentSoft);
        var accentHi = Hex(theme.AccentHi);
        var accentLo = Hex(theme.AccentLo);
        var gold = Hex(theme.Gold);
        var muted = Hex(theme.Muted);

        var deep = Sink(bg, 0.42f);
        var sunken = Mix(Sink(bg, 0.55f), panel, 0.30f);
        var raised = Lift(panel, 0.105f);
        var alt = Lift(panel, 0.045f);
        var faint = Mix(Hex(theme.Faint), bg, 0.42f);

        // ---- field and surfaces
        Put(dict, "BgDeep", deep);
        Put(dict, "Bg", bg);
        Put(dict, "Surface", panel);
        Put(dict, "SurfaceAlt", alt);
        Put(dict, "SurfaceRaised", raised);
        Put(dict, "SurfaceSunken", sunken);

        // ---- lines: the palette states them as tints over the panel, so they arrive opaque already
        Put(dict, "Border", line);
        Put(dict, "BorderSoft", Mix(panel, line, 0.62f));
        Put(dict, "BorderStrong", line2);

        // ---- type
        Put(dict, "TextPrimary", Hex(theme.Text));
        Put(dict, "TextSecondary", muted);
        Put(dict, "TextMuted", Hex(theme.Faint));
        Put(dict, "TextFaint", faint);

        // ---- the accent family
        Put(dict, "Accent", accent);
        Put(dict, "AccentSoft", accentSoft);
        Put(dict, "AccentDeep", accentLo);
        Put(dict, "AccentDim", Mix(panel, accent, 0.42f));
        Put(dict, "AccentTint", Mix(bg, accent, 0.12f));
        Put(dict, "AccentInk", Hex(theme.AccentInk));
        Put(dict, "AccentEdge", accentSoft.WithAlpha(0.40f));
        Put(dict, "AccentShadow", accent);

        // ---- what the study paints with gold, palette by palette
        //
        // The study does not use one rule for all eleven: crimson, violet, noir and steel put their gold
        // on the numbers, percentages and craft targets, while cyan, neon, ember, rose and honey keep
        // their accent there and use gold only for the crafting action. Those choices are read out of
        // the stylesheet into the token table (GoldKicker … GoldSelected), so this is where they land —
        // noir keeps its gold on the values instead of coming out entirely grey.
        var goldSoft = Hex(theme.GoldSoft);
        var text = Hex(theme.Text);
        var note = Hex(theme.Note);
        var kicker = theme.GoldKicker ? gold : accentSoft;
        var statPrimary = theme.GoldValues ? gold : accentSoft;
        var statSecondary = theme.GoldValues ? goldSoft : text;
        var percent = theme.GoldPercent ? gold : accentSoft;
        var highlight = theme.GoldHighlight ? gold : accentSoft;
        var tipTitle = theme.GoldTipHead ? gold : accentSoft;
        var selected = theme.GoldSelected ? gold : accent;

        Put(dict, "Kicker", kicker);
        Put(dict, "StatPrimary", statPrimary);
        Put(dict, "StatSecondary", statSecondary);
        Put(dict, "Percent", percent);
        Put(dict, "Highlight", highlight);
        Put(dict, "TipTitle", tipTitle);
        Put(dict, "SelectedStroke", selected);
        Put(dict, "SelectedStrokeBrush", new SolidColorBrush(selected));

        // the meters the study fills with a gradient: gold into gold-soft where the palette asks for it,
        // the accent or the notable colour otherwise
        Put(dict, "MeterGradient", theme.GoldBars
            ? Gradient(new Point(0, 0.5), new Point(1, 0.5), (gold, 0f), (goldSoft, 1f))
            : Gradient(new Point(0, 0.5), new Point(1, 0.5), (accent, 0f), (accentSoft, 1f)));
        Put(dict, "NotableMeterGradient", theme.GoldBars
            ? Gradient(new Point(0, 0.5), new Point(1, 0.5), (gold, 0f), (goldSoft, 1f))
            : Gradient(new Point(0, 0.5), new Point(1, 0.5), (note, 0f), (accentSoft, 1f)));

        // ---- the secondaries: gold for what the eye should land on, note/mod for the two features
        Put(dict, "Gold", gold);
        Put(dict, "GoldSoft", goldSoft);
        Put(dict, "Note", Hex(theme.Note));
        Put(dict, "Mod", Hex(theme.Mod));
        Put(dict, "Info", Hex(theme.Mod));

        // ---- semantic colours: the same in every palette
        Put(dict, "Cold", Cold);
        Put(dict, "Fire", Fire);
        Put(dict, "Lightning", Lightning);
        Put(dict, "Chaos", Chaos);
        Put(dict, "Physical", Physical);
        Put(dict, "Minion", Minion);
        Put(dict, "PoeRare", PoeRare);
        Put(dict, "PoeMagic", PoeMagic);
        Put(dict, "PoeMagicDim", PoeMagicDim);
        Put(dict, "PoeMagicTint", PoeMagicTint);
        Put(dict, "PoeUnique", PoeUnique);
        Put(dict, "PoeGem", PoeGem);
        Put(dict, "Success", Success);
        Put(dict, "Warning", gold);
        Put(dict, "Danger", Danger);

        // ---- glass, the highlight along a card's top edge, and the dim behind a modal
        Put(dict, "SurfaceGlass", panel.WithAlpha(0.75f));
        Put(dict, "SurfaceGlassAlt", alt.WithAlpha(0.78f));
        Put(dict, "StrokeHighlight", Colors.White.WithAlpha(0.08f));
        Put(dict, "Scrim", bg.WithAlpha(0.90f));

        // ---- the depth the cinematic frame is built on: the glass steps a selected card sits on,
        // the halo and glow the accent throws, and the veils the plate is read through
        Put(dict, "GlassHi", panel.WithAlpha(0.55f));
        Put(dict, "GlassOn", Mix(panel, accent, 0.10f).WithAlpha(0.78f));
        Put(dict, "GlassSel", Mix(panel, accent, 0.08f).WithAlpha(0.55f));
        Put(dict, "Halo", accent.WithAlpha(0.18f));
        Put(dict, "Glow", accent.WithAlpha(0.95f));
        Put(dict, "Track", Colors.White.WithAlpha(0.10f));
        // the three translucent whites the study's chrome is built on: a pill that is chosen, a
        // pill or row under the pointer, and a chip that is simply there
        Put(dict, "TabFill", Colors.White.WithAlpha(0.06f));
        Put(dict, "HoverFill", Colors.White.WithAlpha(0.05f));
        Put(dict, "GhostFill", Colors.White.WithAlpha(0.03f));
        Put(dict, "SwitchTrack", Colors.Black.WithAlpha(0.55f));

        // so a hover can put back "no fill" without reaching for the string "Transparent",
        // which is not a palette key and would resolve to nothing
        Put(dict, "Clear", Colors.Transparent);
        Put(dict, "ClearBrush", new SolidColorBrush(Colors.Transparent));

        Put(dict, "Veil55", bg.WithAlpha(0.55f));
        Put(dict, "Veil70", bg.WithAlpha(0.70f));
        Put(dict, "Veil86", bg.WithAlpha(0.86f));
        Put(dict, "Veil95", bg.WithAlpha(0.95f));

        // ---- brushes
        Put(dict, "BgBrush", new SolidColorBrush(bg));
        Put(dict, "BgDeepBrush", new SolidColorBrush(deep));
        Put(dict, "SurfaceBrush", new SolidColorBrush(panel));
        Put(dict, "SurfaceAltBrush", new SolidColorBrush(alt));
        Put(dict, "SurfaceRaisedBrush", new SolidColorBrush(raised));
        Put(dict, "SurfaceSunkenBrush", new SolidColorBrush(sunken));
        Put(dict, "BorderBrush", new SolidColorBrush(line));
        Put(dict, "BorderSoftBrush", new SolidColorBrush(Mix(panel, line, 0.62f)));
        Put(dict, "BorderStrongBrush", new SolidColorBrush(line2));
        Put(dict, "AccentBrush", new SolidColorBrush(accent));
        Put(dict, "AccentDeepBrush", new SolidColorBrush(accentLo));
        Put(dict, "AccentDimBrush", new SolidColorBrush(Mix(panel, accent, 0.42f)));
        Put(dict, "AccentTintBrush", new SolidColorBrush(Mix(bg, accent, 0.12f)));
        Put(dict, "TextPrimaryBrush", new SolidColorBrush(Hex(theme.Text)));
        Put(dict, "TextSecondaryBrush", new SolidColorBrush(muted));
        Put(dict, "TextMutedBrush", new SolidColorBrush(Hex(theme.Faint)));
        Put(dict, "PoeMagicBrush", new SolidColorBrush(PoeMagic));
        Put(dict, "PoeMagicTintBrush", new SolidColorBrush(PoeMagicTint));
        Put(dict, "PoeMagicDimBrush", new SolidColorBrush(PoeMagicDim));
        Put(dict, "SurfaceGlassBrush", new SolidColorBrush(panel.WithAlpha(0.75f)));
        Put(dict, "SurfaceGlassAltBrush", new SolidColorBrush(alt.WithAlpha(0.78f)));

        // ---- the gradients the depth pass is built on
        Put(dict, "CardGradient", Gradient(
            new Point(0.12, 0), new Point(0.88, 1),
            (raised.WithAlpha(0.65f), 0f),
            (Mix(panel, bg, 0.55f).WithAlpha(0.70f), 0.46f),
            (bg.WithAlpha(0.75f), 1f)));

        Put(dict, "PanelGradient", Gradient(
            new Point(0, 0), new Point(0, 1),
            (raised.WithAlpha(0.55f), 0f),
            (Mix(panel, bg, 0.40f).WithAlpha(0.25f), 1f)));

        Put(dict, "PageGradient", Gradient(
            new Point(0, 0), new Point(0.6, 1),
            (Lift(bg, 0.055f), 0f),
            (bg, 0.55f),
            (deep, 1f)));

        Put(dict, "ButtonGradient", Gradient(
            new Point(0, 0), new Point(0, 1),
            (Lift(panel, 0.14f).WithAlpha(0.55f), 0f),
            (Sink(panel, 0.16f).WithAlpha(0.55f), 1f)));

        Put(dict, "PrimaryGradient", Gradient(
            new Point(0, 0), new Point(0, 1),
            (accentHi, 0f),
            (Mix(accentHi, accentLo, 0.55f), 0.52f),
            (accentLo, 1f)));

        Put(dict, "SidebarGradient", Gradient(
            new Point(0, 0), new Point(0, 1),
            (Sink(bg, 0.16f), 0f),
            (Sink(bg, 0.24f), 0.55f),
            (Sink(bg, 0.34f), 1f)));

        Put(dict, "HeaderGradient", Gradient(
            new Point(0, 0), new Point(0, 1),
            (panel, 0f),
            (Sink(panel, 0.14f), 1f)));

        // Keep the palette's tint on the artwork, but light enough that the image remains legible.
        Put(dict, "PlateWash", new RadialGradientBrush
        {
            Center = new Point(0.52, 0.40),
            Radius = 0.62,
            GradientStops =
            {
                new GradientStop(accent.WithAlpha(0.18f), 0f),
                new GradientStop(accent.WithAlpha(0.06f), 0.55f),
                new GradientStop(accent.WithAlpha(0f), 1f),
            },
        });

        // The palette's note/mod hues remain soft accents rather than competing color fields.
        Put(dict, "PlateNote", new RadialGradientBrush
        {
            Center = new Point(0.80, 0.30),
            Radius = 0.55,
            GradientStops =
            {
                new GradientStop(Hex(theme.Note).WithAlpha(0.12f), 0f),
                new GradientStop(Hex(theme.Note).WithAlpha(0f), 1f),
            },
        });

        Put(dict, "PlateMod", new RadialGradientBrush
        {
            Center = new Point(0.16, 0.46),
            Radius = 0.58,
            GradientStops =
            {
                new GradientStop(Hex(theme.Mod).WithAlpha(0.12f), 0f),
                new GradientStop(Hex(theme.Mod).WithAlpha(0f), 1f),
            },
        });

        // A translucent version of the themed side field keeps text grounded without painting over
        // the image; the open side thins further so each tab's artwork still reads clearly.
        Put(dict, "PlateSide", Gradient(
            new Point(0, 0), new Point(0.86, 0.52),
            (bg.WithAlpha(0.52f), 0f),
            (bg.WithAlpha(0.52f), 0.26f),
            (bg.WithAlpha(0.30f), 0.60f),
            (bg.WithAlpha(0.45f), 1f)));

        // the halo the shade throws into the top right, under the bar
        Put(dict, "PlateHalo", new RadialGradientBrush
        {
            Center = new Point(0.78, 0.20),
            Radius = 0.62,
            GradientStops =
            {
                new GradientStop(accent.WithAlpha(0.10f), 0f),
                new GradientStop(accent.WithAlpha(0f), 1f),
            },
        });

        // Keep a moderate themed veil at the foot, not an almost-opaque replacement for the plate.
        Put(dict, "PlateScrim", Gradient(
            new Point(0.5, 0), new Point(0.5, 1),
            (Colors.Black.WithAlpha(0.04f), 0f),
            (Colors.Black.WithAlpha(0.09f), 0.55f),
            (bg.WithAlpha(0.48f), 1f)));

        Put(dict, "AccentGradient", Gradient(
            new Point(0, 0), new Point(1, 1),
            (accentSoft, 0f),
            (accentLo, 1f)));

        return dict;
    }
}
