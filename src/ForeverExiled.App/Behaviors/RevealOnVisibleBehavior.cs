using System.ComponentModel;
using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Behaviors;

/// <summary>
/// A screen or pane arrives instead of appearing: a short fade with a small upward slide when it
/// becomes visible. Only opacity and translation change, so showing a page never triggers a layout
/// pass, and the animation stops itself when it ends or when the view is hidden again.
/// </summary>
public sealed class RevealOnVisibleBehavior : Behavior<VisualElement>
{
    /// <summary>How long the entrance takes.</summary>
    public uint Duration { get; set; } = 240;

    /// <summary>How far the view rises into place.</summary>
    public double OffsetY { get; set; } = 10;

    private VisualElement? _view;

    private int _generation;

    protected override void OnAttachedTo(VisualElement bindable)
    {
        base.OnAttachedTo(bindable);
        _view = bindable;
        bindable.PropertyChanged += OnViewPropertyChanged;
        if (bindable.IsVisible)
        {
            Play(bindable);
        }
    }

    protected override void OnDetachingFrom(VisualElement bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.PropertyChanged -= OnViewPropertyChanged;
        _generation++;
        bindable.CancelAnimations();
        bindable.Opacity = 1;
        bindable.TranslationY = 0;
        _view = null;
    }

    private void OnViewPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(VisualElement.IsVisible) || _view is not { } view)
        {
            return;
        }

        if (view.IsVisible)
        {
            Play(view);
            return;
        }

        _generation++;
        view.CancelAnimations();
        view.Opacity = 1;
        view.TranslationY = 0;
    }

    private async void Play(VisualElement view)
    {
        var generation = ++_generation;
        view.CancelAnimations();
        view.Opacity = 0;
        view.TranslationY = OffsetY;

        try
        {
            await Task.WhenAll(
                view.FadeToAsync(1, Duration, Easing.CubicOut),
                view.TranslateToAsync(0, 0, Duration, Easing.CubicOut));
        }
        catch (Exception)
        {
            // a view torn down or hidden mid-entrance simply stops animating
        }

        if (generation == _generation)
        {
            view.Opacity = 1;
            view.TranslationY = 0;
        }
    }
}
