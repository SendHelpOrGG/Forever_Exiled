using Microsoft.Maui.Controls.Shapes;

namespace ForeverExiled.App.Views.Controls;

/// <summary>
/// The study's switch, drawn rather than borrowed: a 26 × 15 track with a 9px knob that slides
/// 11 pixels and takes the palette's accent when it is on. The platform Switch cannot be asked for
/// that shape on Windows, and a native toggle sitting in the middle of this frame would read as a
/// control from a different application.
/// </summary>
public sealed class ToggleSwitch : ContentView
{
    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(
        nameof(IsOn),
        typeof(bool),
        typeof(ToggleSwitch),
        false,
        BindingMode.TwoWay,
        propertyChanged: (bindable, _, _) => ((ToggleSwitch)bindable).Sync());

    private readonly Border _track = new()
    {
        StrokeThickness = 1,
        Padding = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 999 },
    };

    private readonly Border _knob = new()
    {
        WidthRequest = 9,
        HeightRequest = 9,
        StrokeThickness = 0,
        Padding = 0,
        HorizontalOptions = LayoutOptions.Start,
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(2, 0),
        StrokeShape = new RoundRectangle { CornerRadius = 999 },
    };

    public ToggleSwitch()
    {
        WidthRequest = 26;
        HeightRequest = 15;

        var host = new Grid { WidthRequest = 26, HeightRequest = 15 };
        host.Add(_track);
        host.Add(_knob);
        Content = host;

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

    private void Sync()
    {
        _knob.SetDynamicResource(BackgroundColorProperty, IsOn ? "Accent" : "TextMuted");
        SyncStroke();
        _ = _knob.TranslateToAsync(IsOn ? 11 : 0, 0, 140, Easing.CubicOut);
    }

    private void SyncStroke() =>
        _track.SetDynamicResource(Border.StrokeProperty, IsOn ? "AccentBrush" : "BorderStrongBrush");
}
