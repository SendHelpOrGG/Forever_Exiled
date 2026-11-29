using ForeverExiled.App.Theming;
using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Behaviors;

/// <summary>
/// The study's hover, in one place.
///
/// On 8081 every surface answers the pointer: a card lifts two pixels, takes the accent border, the
/// brighter glass and the accent's glow; a chip takes the accent edge; a line of text steps up from
/// muted to the palette's text colour. Those are four different elements doing four different
/// things, so the mechanism is one behaviour and the differences are keys:
///
///     TintKey / RestingTintKey        the background, hovered and at rest
///     StrokeKey / RestingStrokeKey    a Border's stroke, hovered and at rest
///     TextKey / RestingTextKey        a Label's text colour, hovered and at rest
///     GlowKey                         a shadow thrown in the palette's accent
///     LiftX / LiftY                   the small translation the pointer buys
///
/// Everything is written as a dynamic resource, including the restore, so a palette change while the
/// pointer is resting on something does not leave that one element on the old colours.
/// </summary>
public sealed class HoverBehavior : Behavior<View>
{
    /// <summary>Palette key for the background while hovered. Empty leaves the background alone.</summary>
    public string TintKey { get; set; } = string.Empty;

    /// <summary>Palette key the background returns to. Empty keeps whatever the element already asked for.</summary>
    public string RestingTintKey { get; set; } = string.Empty;

    /// <summary>Palette key for a Border's stroke while hovered.</summary>
    public string StrokeKey { get; set; } = string.Empty;

    /// <summary>Palette key the stroke returns to.</summary>
    public string RestingStrokeKey { get; set; } = string.Empty;

    /// <summary>Palette key for a Label's text colour while hovered.</summary>
    public string TextKey { get; set; } = string.Empty;

    /// <summary>Palette key the text colour returns to.</summary>
    public string RestingTextKey { get; set; } = string.Empty;

    /// <summary>Palette key for the glow, e.g. "Glow" for the accent at full strength.</summary>
    public string GlowKey { get; set; } = string.Empty;

    /// <summary>Pixels to slide while hovered — the study's card moves 2 to the right.</summary>
    public double LiftX { get; set; }

    /// <summary>Pixels to rise while hovered — the study's picks move 1 up.</summary>
    public double LiftY { get; set; }

    /// <summary>A small scale the study uses on the brand mark.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>Degrees to turn while hovered — the study's gear mark takes 60.</summary>
    public double Rotation { get; set; }

    public double GlowRadius { get; set; } = 26;

    public double GlowOffsetY { get; set; } = 18;

    private View? _view;
    private PointerGestureRecognizer? _pointer;
    private bool _hovered;

    /// <summary>The shadow the element already owned, put back on the way out.</summary>
    private Shadow? _restingShadow;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);

        _view = bindable;
        _restingShadow = bindable.Shadow;
        _pointer = new PointerGestureRecognizer();
        _pointer.PointerEntered += OnEntered;
        _pointer.PointerExited += OnLeft;
        bindable.GestureRecognizers.Add(_pointer);
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);

        if (_pointer is not null)
        {
            _pointer.PointerEntered -= OnEntered;
            _pointer.PointerExited -= OnLeft;
            bindable.GestureRecognizers.Remove(_pointer);
            _pointer = null;
        }

        if (_hovered)
        {
            Restore();
        }

        _view = null;
    }

    private void OnEntered(object? sender, PointerEventArgs e)
    {
        if (_view is null || _hovered)
        {
            return;
        }

        _hovered = true;
        Apply();
    }

    private void OnLeft(object? sender, PointerEventArgs e)
    {
        if (_view is null || !_hovered)
        {
            return;
        }

        _hovered = false;
        Restore();
    }

    private void Apply()
    {
        var view = _view!;

        if (TintKey.Length > 0)
        {
            view.SetDynamicResource(VisualElement.BackgroundColorProperty, TintKey);
        }

        if (StrokeKey.Length > 0 && view is Border border)
        {
            border.SetDynamicResource(Border.StrokeProperty, StrokeKey);
        }

        if (TextKey.Length > 0 && view is Label label)
        {
            label.SetDynamicResource(Label.TextColorProperty, TextKey);
        }

        if (GlowKey.Length > 0)
        {
            view.Shadow = new Shadow
            {
                Brush = new SolidColorBrush(ThemeColor(GlowKey)),
                Offset = new Point(0, GlowOffsetY),
                Radius = (float)GlowRadius,
                Opacity = 0.55f,
            };
        }

        if (LiftX != 0 || LiftY != 0)
        {
            _ = view.TranslateToAsync(LiftX, LiftY, 90, Easing.CubicOut);
        }

        if (Scale != 1)
        {
            _ = view.ScaleToAsync(Scale, 140, Easing.CubicOut);
        }

        if (Rotation != 0)
        {
            _ = view.RotateToAsync(Rotation, 250, Easing.CubicOut);
        }
    }

    private void Restore()
    {
        var view = _view!;

        if (RestingTintKey.Length > 0)
        {
            view.SetDynamicResource(VisualElement.BackgroundColorProperty, RestingTintKey);
        }

        if (RestingStrokeKey.Length > 0 && view is Border border)
        {
            border.SetDynamicResource(Border.StrokeProperty, RestingStrokeKey);
        }

        if (RestingTextKey.Length > 0 && view is Label label)
        {
            label.SetDynamicResource(Label.TextColorProperty, RestingTextKey);
        }

        if (GlowKey.Length > 0)
        {
            // Shadow is annotated non-null but a view with no shadow holds null; the null-forgiving
            // operator is what the annotation and the property's actual default disagree about.
            view.Shadow = _restingShadow!;
        }

        if (LiftX != 0 || LiftY != 0)
        {
            _ = view.TranslateToAsync(0, 0, 110, Easing.CubicOut);
        }

        if (Scale != 1)
        {
            _ = view.ScaleToAsync(1, 160, Easing.CubicOut);
        }

        if (Rotation != 0)
        {
            _ = view.RotateToAsync(0, 250, Easing.CubicOut);
        }
    }

    /// <summary>
    /// The palette's current colour for a key. The glow is a Shadow, whose brush cannot be a dynamic
    /// resource — so it is the one value read here and then frozen for the life of the hover.
    /// </summary>
    private static Color ThemeColor(string key) => ThemeManager.ColorOf(key);
}
