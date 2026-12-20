using Microsoft.Maui.Controls.Shapes;

namespace ForeverExiled.App.Views.Controls;

/// <summary>
/// The study's switch, drawn rather than borrowed: a 26 × 15 track with a 9px knob that slides
/// 11 pixels and takes the palette's accent when it is on. Callers can enlarge it per view; the
/// default preserves its size on screens that have not adopted the larger study scale. The platform
/// Switch cannot be asked for that shape on Windows, and a native toggle sitting in this frame would
/// read as a control from a different application.
/// </summary>
public sealed class ToggleSwitch : ContentView
{
    private const double TrackWidth = 26;
    private const double TrackHeight = 15;
    private const double KnobSize = 9;
    private const double KnobOffset = 11;
    private const double KnobInset = 2;

    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(
        nameof(IsOn),
        typeof(bool),
        typeof(ToggleSwitch),
        false,
        BindingMode.TwoWay,
        propertyChanged: (bindable, _, _) => ((ToggleSwitch)bindable).Sync());

    public static readonly BindableProperty ScaleFactorProperty = BindableProperty.Create(
        nameof(ScaleFactor),
        typeof(double),
        typeof(ToggleSwitch),
        1d,
        validateValue: (_, value) => value is double scale && scale > 0,
        propertyChanged: (bindable, _, _) => ((ToggleSwitch)bindable).ApplyScale());

    private readonly Border _track = new()
    {
        StrokeThickness = 1,
        Padding = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 999 },
    };

    private readonly Border _knob = new()
    {
        WidthRequest = KnobSize,
        HeightRequest = KnobSize,
        StrokeThickness = 0,
        Padding = 0,
        HorizontalOptions = LayoutOptions.Start,
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(KnobInset, 0),
        StrokeShape = new RoundRectangle { CornerRadius = 999 },
    };

    private readonly Grid _host = new();

    public ToggleSwitch()
    {
        _host.Add(_track);
        _host.Add(_knob);
        Content = _host;
        ApplyScale();

        _track.SetDynamicResource(BackgroundColorProperty, "SwitchTrack");

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsOn = !IsOn;
        GestureRecognizers.Add(tap);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => _track.SetDynamicResource(Border.StrokeProperty, "AccentBrush");
        pointer.PointerExited += (_, _) => SyncStroke();
        GestureRecognizers.Add(pointer);

        Sync();
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Optional per-instance size multiplier; the default preserves other screens.</summary>
    public double ScaleFactor
    {
        get => (double)GetValue(ScaleFactorProperty);
        set => SetValue(ScaleFactorProperty, value);
    }

    private void ApplyScale()
    {
        var scale = ScaleFactor;
        WidthRequest = TrackWidth * scale;
        HeightRequest = TrackHeight * scale;
        _host.WidthRequest = TrackWidth * scale;
        _host.HeightRequest = TrackHeight * scale;
        _track.StrokeThickness = scale;
        _knob.WidthRequest = KnobSize * scale;
        _knob.HeightRequest = KnobSize * scale;
        _knob.Margin = new Thickness(KnobInset * scale, 0);

        if (IsOn)
        {
            _ = _knob.TranslateToAsync(KnobOffset * scale, 0, 140, Easing.CubicOut);
        }
    }

    private void Sync()
    {
        _track.SetDynamicResource(BackgroundColorProperty, IsOn ? "AccentTint" : "SwitchTrack");
        _knob.SetDynamicResource(BackgroundColorProperty, IsOn ? "Accent" : "TextMuted");
        SyncStroke();
        _ = _knob.TranslateToAsync(IsOn ? KnobOffset * ScaleFactor : 0, 0, 160, Easing.CubicOut);
    }

    private void SyncStroke() =>
        _track.SetDynamicResource(Border.StrokeProperty, IsOn ? "AccentBrush" : "BorderStrongBrush");
}
