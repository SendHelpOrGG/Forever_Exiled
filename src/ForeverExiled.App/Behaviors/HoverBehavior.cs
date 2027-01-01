using ForeverExiled.App.Theming;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;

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
///     GlowKey / GlowRadius / ...      a shadow thrown in the palette's accent while hovered
///     RestingGlowKey / ...            the same shadow at rest — the button that glows before you
///                                     reach it, as the study's sync button does
///     RingKey / RingWidth             a Button's own border, drawn only under the pointer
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

    /// <summary>Scale while the pointer is held down — the press feedback on cards and buttons.</summary>
    public double PressScale { get; set; } = 1;

    /// <summary>Degrees to turn while hovered — the study's gear mark takes 60.</summary>
    public double Rotation { get; set; }

    public double GlowRadius { get; set; } = 26;

    public double GlowOffsetY { get; set; } = 18;

    /// <summary>How strongly the hovered glow reads. The study's button glows at .85 of its accent.</summary>
    public double GlowOpacity { get; set; } = 0.55;

    /// <summary>Palette key for a shadow the element carries before the pointer arrives.</summary>
    public string RestingGlowKey { get; set; } = string.Empty;

    /// <summary>Radius of the resting glow. The study's sync button sits on 26px of accent.</summary>
    public double RestingGlowRadius { get; set; } = 26;

    /// <summary>Downward offset of the resting glow.</summary>
    public double RestingGlowOffsetY { get; set; } = 10;

    /// <summary>How strongly the resting glow reads.</summary>
    public double RestingGlowOpacity { get; set; } = 0.9;

    /// <summary>
    /// Palette key for a Button's own border under the pointer — the study's hover ring, drawn as
    /// `0 0 0 1px accent-soft` around a filled pill. Empty leaves the border alone.
    /// </summary>
    public string RingKey { get; set; } = string.Empty;

    /// <summary>Width of that ring. A Button has one border, so a ring is a border rather than a shadow.</summary>
    public double RingWidth { get; set; } = 1;

    private View? _view;
    private PointerGestureRecognizer? _pointer;
    private bool _hovered;

    /// <summary>The shadow the element already owned, put back on the way out.</summary>
    private Shadow? _ownedShadow;

    /// <summary>The palette's shadow, worn at rest; null when the element asked for none.</summary>
    private Shadow? _restingGlow;

    /// <summary>
    /// The palette's shadow, worn under the pointer. Built once and worn again: a shadow is a
    /// rasterised layer, and the list rebuilds it on every crossing of a row — a sweep down ten rows
    /// made ten of them. A palette change drops it, so it can never stay on the old accent.
    /// </summary>
    private Shadow? _hoverGlow;

    /// <summary>Subscribes the resting glow to palette changes, so it cannot stay on the old accent.</summary>
    private EventHandler? _paletteChanged;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);

        _view = bindable;
        _ownedShadow = bindable.Shadow;

        if (RestingGlowKey.Length > 0)
        {
            _restingGlow = BuildShadow(RestingGlowKey, RestingGlowRadius, RestingGlowOffsetY, RestingGlowOpacity);
            bindable.Shadow = _restingGlow;
        }

        if (RestingGlowKey.Length > 0 || GlowKey.Length > 0)
        {
            EventHandler paletteChanged = (_, _) =>
            {
                _hoverGlow = null;

                if (RestingGlowKey.Length > 0)
                {
                    _restingGlow = BuildShadow(RestingGlowKey, RestingGlowRadius, RestingGlowOffsetY, RestingGlowOpacity);
                }

                if (_view is null)
                {
                    return;
                }

                if (_hovered && GlowKey.Length > 0)
                {
                    _view.Shadow = HoverGlow();
                }
                // the branch above rebuilt it, but the compiler cannot see that through the
                // lambda: `Shadow` is annotated non-null, so the check has to be spelled out
                else if (!_hovered && RestingGlowKey.Length > 0 && _restingGlow is not null)
                {
                    _view.Shadow = _restingGlow;
                }
            };
            _paletteChanged = paletteChanged;
            ThemeManager.Changed += paletteChanged;
        }

        _pointer = new PointerGestureRecognizer();
        _pointer.PointerEntered += OnEntered;
        _pointer.PointerExited += OnLeft;
        if (PressScale != 1)
        {
            _pointer.PointerPressed += OnPressed;
            _pointer.PointerReleased += OnReleased;
        }
        bindable.GestureRecognizers.Add(_pointer);
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);

        if (_pointer is not null)
        {
            _pointer.PointerEntered -= OnEntered;
            _pointer.PointerExited -= OnLeft;
            if (PressScale != 1)
            {
                _pointer.PointerPressed -= OnPressed;
                _pointer.PointerReleased -= OnReleased;
            }
            bindable.GestureRecognizers.Remove(_pointer);
            _pointer = null;
        }

        if (_hovered)
        {
            _hovered = false;
            Restore(animate: false);
        }

        // A recycled row can be detached while its lift is still running; stop the animation
        // instead of letting it tick on a view that is being reused for another item. Paint-only
        // hover rows start no animation, so skip the native cancel call on every recycle.
        if (LiftX != 0 || LiftY != 0 || Rotation != 0 || Scale != 1 || PressScale != 1)
        {
            bindable.CancelAnimations();
        }
        if (Scale != 1 || PressScale != 1)
        {
            bindable.Scale = 1;
        }

        if (_paletteChanged is not null)
        {
            ThemeManager.Changed -= _paletteChanged;
            _paletteChanged = null;
        }

        _restingGlow = null;
        _hoverGlow = null;
        _ownedShadow = null;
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

    private void OnPressed(object? sender, PointerEventArgs e)
    {
        if (_view is not { } view || PressScale == 1)
        {
            return;
        }

        _ = view.ScaleToAsync(PressScale, 90, Easing.CubicOut);
    }

    private void OnReleased(object? sender, PointerEventArgs e)
    {
        if (_view is not { } view || PressScale == 1)
        {
            return;
        }

        _ = view.ScaleToAsync(_hovered && Scale != 1 ? Scale : 1, 140, Easing.CubicOut);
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
            view.Shadow = HoverGlow();
        }

        if (LiftX != 0 || LiftY != 0)
        {
            _ = view.TranslateToAsync(ScreenPixels(LiftX), ScreenPixels(LiftY), 90, Easing.CubicOut);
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

    private void Restore(bool animate = true)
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

        if (RingKey.Length > 0 && view is Button ringed)
        {
            ringed.BorderWidth = 0;
        }

        if (GlowKey.Length > 0)
        {
            // Shadow is annotated non-null but a view with no shadow holds null; the null-forgiving
            // operator is what the annotation and the property's actual default disagree about.
            view.Shadow = (RestingGlowKey.Length > 0 ? _restingGlow : _ownedShadow)!;
        }

        if (!animate)
        {
            if (LiftX != 0 || LiftY != 0) view.TranslationX = view.TranslationY = 0;
            if (Scale != 1 || PressScale != 1) view.Scale = 1;
            if (Rotation != 0) view.Rotation = 0;
            return;
        }

        if (LiftX != 0 || LiftY != 0)
        {
            _ = view.TranslateToAsync(0, 0, 110, Easing.CubicOut);
        }

        if (Scale != 1 || PressScale != 1)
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

    /// <summary>
    /// A distance that lands on whole screen pixels. The study's lift is 2.3 points, and a card that
    /// stops on part of a pixel has its text resampled — the words go soft for as long as the pointer
    /// rests on it. Snapping keeps the same motion on every screen scale and keeps the words sharp.
    /// </summary>
    private static double ScreenPixels(double points)
    {
        var density = DeviceDisplay.Current.MainDisplayInfo.Density;
        return density <= 0 ? Math.Round(points) : Math.Round(points * density) / density;
    }

    private Shadow HoverGlow() =>
        _hoverGlow ??= BuildShadow(GlowKey, GlowRadius, GlowOffsetY, GlowOpacity);

    /// <summary>One shadow, built from the live palette rather than a colour baked into XAML.</summary>
    private static Shadow BuildShadow(string key, double radius, double offsetY, double opacity) => new()
    {
        Brush = new SolidColorBrush(ThemeColor(key)),
        Offset = new Point(0, offsetY),
        Radius = (float)radius,
        Opacity = (float)opacity,
    };
}
