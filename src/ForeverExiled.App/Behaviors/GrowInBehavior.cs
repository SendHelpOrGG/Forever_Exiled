using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Behaviors;

/// <summary>
/// The study's meters grow: a bar animates out from its left edge over 0.9s on a cubic curve, rather
/// than appearing at its full length. The dashboards read as measurements being taken rather than as
/// numbers already settled.
///
/// The width itself is a binding (a percentage of the track, through PercentWidth), so the behaviour
/// watches the bound value instead of owning it: a new combination animates from zero again, and the
/// left edge stays pinned because the view is scaled from its start, not its centre.
/// </summary>
public sealed class GrowInBehavior : Behavior<View>
{
    /// <summary>How long the bar takes to reach its length. The stylesheet asks for .9s.</summary>
    public uint Duration { get; set; } = 900;

    /// <summary>How far along the curve the bar starts, so a fast redraw never looks like a jump.</summary>
    public double Delay { get; set; }

    private View? _view;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        _view = bindable;
        bindable.AnchorX = 0;
        bindable.PropertyChanged += OnViewPropertyChanged;
        _ = GrowAsync(bindable);
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.PropertyChanged -= OnViewPropertyChanged;
        _view = null;
    }

    private void OnViewPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(VisualElement.WidthRequest) && _view is { } view)
        {
            _ = GrowAsync(view);
        }
    }

    private async Task GrowAsync(View view)
    {
        try
        {
            if (Delay > 0)
            {
                await Task.Delay((int)Delay);
            }

            view.ScaleX = 0;
            // X only: the bar grows along its length, its three pixels of height are fixed
            await view.ScaleXToAsync(1, Duration, Easing.CubicOut);
        }
        catch (Exception)
        {
            // a view torn down mid-animation is not an error: it simply stops growing
            view.ScaleX = 1;
        }
    }
}
