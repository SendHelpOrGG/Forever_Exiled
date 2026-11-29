using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Behaviors;

/// <summary>
/// Turns a rotation the XAML asks for into a rotation the pointer can watch. The gear in the bar is
/// rotated by a trigger (60° while its tab is hovered or chosen); a trigger sets the value, it cannot
/// animate it, so the value arrives here and is eased into place over a quarter of a second — the
/// stylesheet's `.a-tab-set:hover svg { transform: rotate(60deg); transition: transform .25s }`.
/// </summary>
public sealed class RotateOnChangeBehavior : Behavior<View>
{
    /// <summary>How long the turn takes.</summary>
    public uint Duration { get; set; } = 250;

    private View? _view;

    private bool _turning;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        _view = bindable;
        bindable.PropertyChanged += OnViewPropertyChanged;
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.PropertyChanged -= OnViewPropertyChanged;
        _view = null;
    }

    private async void OnViewPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(VisualElement.Rotation) || _view is not { } view || _turning)
        {
            return;
        }

        var target = view.Rotation;
        _turning = true;
        try
        {
            // start from where the last turn left the view rather than from the value just set
            await view.RotateToAsync(target, Duration, Easing.CubicOut);
        }
        catch (Exception)
        {
            view.Rotation = target;
        }
        finally
        {
            _turning = false;
        }
    }
}
