using System.Collections.Generic;
using ForeverExiled.App.Theming;
using ForeverExiled.App.ViewModels;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace ForeverExiled.App.Views.Controls;

/// <summary>
/// The jewel card the study hangs off a hovered combination: a name over the base type in the
/// palette's accent, the item's own lines — item level, passives, the notable's modifier and the
/// notables themselves — and the jewel's art at the foot.
///
/// It is built in code because every line arrives as <see cref="JewelLine"/> with its own kind, and
/// a flat list is far easier to follow than a nest of bindable layouts. Every colour is set as a
/// dynamic resource rather than a value, so the card is still the palette's a moment after the theme
/// changes under it.
/// </summary>
public sealed class ClusterJewelCard : ContentView
{
    private const double UiScale = 1.15;

    /// <summary>The study's tooltip width, enlarged with the cluster view.</summary>
    public const double CardWidth = 316 * UiScale;

    public static readonly BindableProperty CardProperty = BindableProperty.Create(
        nameof(Card),
        typeof(JewelCard),
        typeof(ClusterJewelCard),
        propertyChanged: (bindable, _, _) => ((ClusterJewelCard)bindable).Rebuild());

    /// <summary>How many jewels' worth of built cards to keep. Two screens of rows and no more.</summary>
    private const int Kept = 20;

    /// <summary>
    /// The built card for each jewel, kept so that sliding the pointer back over a row is free.
    ///
    /// Every hover used to rebuild this whole tree — a head, eight labels, the hairlines, the tag row,
    /// the art, and a border carrying its scaled shadow — and then measure it. Crossing ten rows quickly
    /// did that ten times in a few hundred milliseconds, which is the freeze reported when the pointer
    /// is dragged down the list. The card for a jewel does not change, so it is built once and shown
    /// again from here; the height is remembered beside it for the same reason.
    /// </summary>
    private readonly Dictionary<JewelCard, View> _built = new();
    private readonly Dictionary<JewelCard, double> _heights = new();

    public ClusterJewelCard()
    {
        WidthRequest = CardWidth;
        InputTransparent = true;

        // A built card has already taken the tag chips' own colours, which come from the palette and
        // are not dynamic resources. A palette change drops what was built, so the next hover builds
        // the card the app is wearing now.
        ThemeManager.Changed += (_, _) =>
        {
            _built.Clear();
            _heights.Clear();

            if (Card is null)
            {
                Content = null!;
                return;
            }

            Rebuild();
        };
    }

    public JewelCard? Card
    {
        get => (JewelCard?)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    /// <summary>Which palette key a line of the item card is printed in.</summary>
    private static string KeyFor(JewelLineKind kind) => kind switch
    {
        JewelLineKind.Notable => "Note",
        JewelLineKind.Modifier => "Mod",
        JewelLineKind.Corrupt => "Danger",
        JewelLineKind.Fractured => "TextMuted",
        JewelLineKind.Faint => "TextMuted",
        _ => "TextSecondary",
    };

    private static Label Line(string text, string key, double size, FontAttributes attributes = FontAttributes.None)
    {
        var label = new Label
        {
            Text = text,
            FontSize = size,
            FontAttributes = attributes,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.WordWrap,
        };

        label.SetDynamicResource(Label.TextColorProperty, key);
        return label;
    }

    private static BoxView Hairline(double top, double bottom) => new()
    {
        HeightRequest = UiScale,
        Margin = new Thickness(0, top * UiScale, 0, bottom * UiScale),
    };

    /// <summary>
    /// The card's height for a jewel, measured once. The frame centres the card on the row it is
    /// hanging beside, so it needs the height before the card has been on screen.
    /// </summary>
    public double HeightFor(JewelCard card)
    {
        if (_heights.TryGetValue(card, out var known))
        {
            return known;
        }

        // whatever the binding has done by now, measure this jewel's card and not the last one's
        if (!ReferenceEquals(Card, card))
        {
            Card = card;
        }

        var measured = Content is View content ? content.Measure(CardWidth, double.PositiveInfinity).Height : 0;
        var height = measured > 0 ? measured : 380 * UiScale;
        _heights[card] = height;
        return height;
    }

    private void Rebuild()
    {
        if (Card is not { } card)
        {
            // ContentView.Content is annotated non-null; a card with nothing to show holds null
            Content = null!;
            return;
        }

        if (_built.TryGetValue(card, out var built))
        {
            Content = built;
            return;
        }

        if (_built.Count >= Kept)
        {
            // the rows are pooled and re-pointed, so a long session makes a jewel card per re-point;
            // keeping them all would be a leak wearing a cache's clothes
            _built.Clear();
            _heights.Clear();
        }

        var view = Build(card);
        _built[card] = view;
        Content = view;
    }

    private View Build(JewelCard card)
    {
        // ---- the head: name over the base type, on the selected-glass step the study gives it
        var head = new VerticalStackLayout
        {
            Padding = new Thickness(12 * UiScale, 9 * UiScale, 12 * UiScale, 8 * UiScale),
            Spacing = 2 * UiScale,
        };

        head.SetDynamicResource(BackgroundColorProperty, "GlassSel");
        head.Add(Line(card.BaseType.ToUpperInvariant(), "TextSecondary", 10.5 * UiScale, FontAttributes.Bold));

        var headRule = Hairline(6, 0);
        headRule.SetDynamicResource(BoxView.ColorProperty, "BorderStrong");
        head.Add(headRule);

        if (card.HasName)
        {
            // the name sits above the base type in the study's header, so it goes in first
            // noir prints the jewel's name in its gold where the other palettes use the accent
            head.Children.Insert(0, Line(card.Name, "TipTitle", 16.5 * UiScale, FontAttributes.Bold));
        }

        // ---- the body: the item's own lines, each in the colour its kind earns
        var body = new VerticalStackLayout
        {
            Padding = new Thickness(14 * UiScale, 9 * UiScale, 14 * UiScale, 0),
            Spacing = 3 * UiScale,
        };

        foreach (var line in card.Lines)
        {
            if (line.ShowDivider)
            {
                var rule = Hairline(4, 3);
                rule.SetDynamicResource(BoxView.ColorProperty, "Border");
                body.Add(rule);
                continue;
            }

            if (line.IsTags)
            {
                body.Add(BuildTags(line.Chips));
                continue;
            }

            body.Add(Line(line.Text, KeyFor(line.Kind), 11.5 * UiScale));
        }

        if (card.HasIcon)
        {
            body.Add(new Image
            {
                Source = card.IconSource,
                WidthRequest = 40 * UiScale,
                HeightRequest = 40 * UiScale,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 8 * UiScale, 0, 10 * UiScale),
            });
        }

        var shell = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 0, 6 * UiScale) };
        shell.Add(head);
        shell.Add(body);

        var frame = new Border
        {
            BackgroundColor = Color.FromArgb("#08070C"),
            StrokeThickness = UiScale,
            StrokeShape = new RoundRectangle { CornerRadius = 10 * UiScale },
            Padding = 0,
            Shadow = new Shadow
            {
                Brush = new SolidColorBrush(Colors.Black),
                Offset = new Point(0, 44 * UiScale),
                Radius = (float)(90 * UiScale),
                Opacity = 0.55f,
            },
            Content = shell,
        };

        frame.SetDynamicResource(Border.StrokeProperty, "AccentBrush");
        return frame;
    }

    /// <summary>The mod tags a notable is gated by, kept as the chips the tables already use.</summary>
    private static FlexLayout BuildTags(IReadOnlyList<TagChipItem> chips)
    {
        var row = new FlexLayout
        {
            Direction = FlexDirection.Row,
            Wrap = FlexWrap.Wrap,
            JustifyContent = FlexJustify.Center,
            Margin = new Thickness(0, 4 * UiScale, 0, 3 * UiScale),
        };

        foreach (var chip in chips)
        {
            row.Add(new Border
            {
                BackgroundColor = chip.TintColor,
                Stroke = chip.BorderColor,
                StrokeThickness = UiScale,
                StrokeShape = new RoundRectangle { CornerRadius = 3 * UiScale },
                Padding = new Thickness(5 * UiScale, 0),
                Margin = new Thickness(2 * UiScale, 0),
                Content = new Label
                {
                    Text = chip.Label,
                    TextColor = chip.TextColor,
                    FontSize = 11 * UiScale,
                    VerticalOptions = LayoutOptions.Center,
                },
            });
        }

        return row;
    }
}
