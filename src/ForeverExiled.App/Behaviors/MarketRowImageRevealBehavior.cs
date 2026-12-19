using System.ComponentModel;
using ForeverExiled.App.ViewModels;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using WinUIImage = Microsoft.UI.Xaml.Controls.Image;
using WinBitmapSource = Microsoft.UI.Xaml.Media.Imaging.BitmapSource;

namespace ForeverExiled.App.Behaviors;

/// <summary>Fades a recycled Market row in once its item icon has decoded.</summary>
public sealed class MarketRowImageRevealBehavior : Behavior<Border>
{
    private const uint FadeDuration = 180;
    private static readonly TimeSpan LoadFallbackDelay = TimeSpan.FromMilliseconds(2500);

    private Border? _row;
    private Border? _iconFrame;
    private Image? _icon;
    private string _readySource = string.Empty;
    private string _pendingSource = string.Empty;
    private double _visibleOpacity = 1;
    private int _generation;
    private int _fallbackGeneration = -1;
    private bool _loading;
    private bool _revealed;
    private bool _initialized;

    protected override void OnAttachedTo(Border bindable)
    {
        base.OnAttachedTo(bindable);
        _row = bindable;
        _visibleOpacity = bindable.Opacity;
        bindable.Opacity = 0;
        bindable.Loaded += OnLoaded;
        bindable.BindingContextChanged += OnBindingContextChanged;
        AttachIcon();
    }

    protected override void OnDetachingFrom(Border bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.Loaded -= OnLoaded;
        bindable.BindingContextChanged -= OnBindingContextChanged;
        Reset();
        DetachIcon();
        bindable.Opacity = _visibleOpacity;
        _row = null;
    }

    private void OnLoaded(object? sender, EventArgs args)
    {
        AttachIcon();
        Reconcile(allowUntrackedImage: !_initialized);
        _initialized |= _row?.BindingContext is not null;
    }

    private void OnBindingContextChanged(object? sender, EventArgs args)
    {
        Reset();
        if (_row?.BindingContext is null)
        {
            return;
        }

        var row = _row;
        var generation = _generation;
        row.Dispatcher.Dispatch(() =>
        {
            if (!IsCurrent(row, generation)) return;
            AttachIcon();
            Reconcile(allowUntrackedImage: !_initialized);
            _initialized = true;
        });
    }

    private void AttachIcon()
    {
        if (_row is null) return;
        var image = FindFirstImage(_row);
        if (ReferenceEquals(image, _icon)) return;

        DetachIcon();
        _icon = image;
        _iconFrame = image?.Parent as Border;
        _readySource = string.Empty;
        if (_icon is not null)
        {
            _icon.PropertyChanged += OnIconPropertyChanged;
            _icon.HandlerChanged += OnIconHandlerChanged;
        }
    }

    private void DetachIcon()
    {
        if (_icon is not null)
        {
            _icon.PropertyChanged -= OnIconPropertyChanged;
            _icon.HandlerChanged -= OnIconHandlerChanged;
            _icon.CancelAnimations();
            _icon.Opacity = 1;
        }

        if (_iconFrame is not null) _iconFrame.Opacity = 1;
        _icon = null;
        _iconFrame = null;
    }

    private void OnIconPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(Image.IsLoading) || sender is not Image image || _row is not { } row)
            return;

        var source = SourceKey(image);
        var isLoading = image.IsLoading;
        row.Dispatcher.Dispatch(() => OnLoadingChanged(image, source, isLoading));
    }

    private void OnIconHandlerChanged(object? sender, EventArgs args)
    {
        if (_row is not { } row) return;
        var generation = _generation;
        row.Dispatcher.Dispatch(() =>
        {
            if (IsCurrent(row, generation)) Reconcile(allowUntrackedImage: !_initialized);
        });
    }

    private void OnLoadingChanged(Image image, string source, bool isLoading)
    {
        if (!ReferenceEquals(_icon, image) || SourceKey(image) != source ||
            _row?.BindingContext is not EconomyMarketRow)
            return;

        if (isLoading)
        {
            if (source.Length == 0) return;
            _pendingSource = source;
            _loading = true;
            if (source == _readySource && HasDecodedImage(image))
            {
                _loading = false;
                CancelFallback();
                Reveal(iconReady: true);
            }
            else
            {
                HideUntilReady();
                ScheduleFallback();
            }

            return;
        }

        if (!_loading || source.Length == 0 || source != _pendingSource) return;
        _loading = false;
        CancelFallback();
        if (HasDecodedImage(image))
        {
            _readySource = source;
            Reveal(iconReady: true);
        }
        else
        {
            _readySource = string.Empty;
            Reveal(iconReady: false);
        }
    }

    private void Reconcile(bool allowUntrackedImage)
    {
        if (_row?.BindingContext is not EconomyMarketRow marketRow) return;
        AttachIcon();

        if (_icon is not { } image || SourceKey(image).Length == 0)
        {
            if (!marketRow.HasImage) Reveal(iconReady: false);
            else ScheduleFallback();
            return;
        }

        var source = SourceKey(image);
        if (source == _readySource && HasDecodedImage(image))
        {
            _pendingSource = source;
            _loading = false;
            CancelFallback();
            Reveal(iconReady: true);
        }
        else if (image.IsLoading)
        {
            _pendingSource = source;
            _loading = true;
            HideUntilReady();
            ScheduleFallback();
        }
        else if (_loading && source == _pendingSource && HasDecodedImage(image))
        {
            _loading = false;
            _readySource = source;
            CancelFallback();
            Reveal(iconReady: true);
        }
        else if (allowUntrackedImage && _readySource.Length == 0 && HasDecodedImage(image))
        {
            _pendingSource = source;
            _readySource = source;
            Reveal(iconReady: true);
        }
        else
        {
            _pendingSource = source;
            HideUntilReady();
            ScheduleFallback();
        }
    }

    private void Reset()
    {
        _generation++;
        CancelFallback();
        _revealed = false;
        _loading = false;
        _pendingSource = string.Empty;
        if (_row is { } row)
        {
            row.CancelAnimations();
            row.Opacity = 0;
        }

        if (_icon is { } image)
        {
            image.CancelAnimations();
            image.Opacity = 0;
        }

        if (_iconFrame is not null) _iconFrame.Opacity = 1;
    }

    private void HideUntilReady()
    {
        if (_row is { } row && _revealed)
        {
            row.CancelAnimations();
            row.Opacity = 0;
            _revealed = false;
            _generation++;
        }

        if (_icon is not null) _icon.Opacity = 0;
        if (_iconFrame is not null) _iconFrame.Opacity = 1;
    }

    private void Reveal(bool iconReady)
    {
        if (_row is not { } row) return;
        if (iconReady)
        {
            if (_iconFrame is not null) _iconFrame.Opacity = 1;
            if (_icon is { } image)
            {
                if (_revealed && image.Opacity < 1) _ = FadeIconAsync(image, _generation);
                else if (!_revealed) image.Opacity = 1;
            }
        }
        else
        {
            if (_icon is not null) _icon.Opacity = 0;
            if (_iconFrame is not null) _iconFrame.Opacity = 0;
        }

        if (_revealed) return;
        _revealed = true;
        _ = FadeRowAsync(row, _generation);
    }

    private void ScheduleFallback()
    {
        if (_row is not { } row || _revealed || _fallbackGeneration == _generation) return;
        var generation = _generation;
        _fallbackGeneration = generation;
        row.Dispatcher.DispatchDelayed(LoadFallbackDelay, () =>
        {
            if (!IsCurrent(row, generation) || _revealed || _fallbackGeneration != generation) return;
            _fallbackGeneration = -1;
            if (_icon is { } image && _loading && SourceKey(image) == _pendingSource &&
                !image.IsLoading && HasDecodedImage(image))
            {
                _loading = false;
                _readySource = _pendingSource;
                Reveal(iconReady: true);
            }
            else
            {
                Reveal(iconReady: false);
            }
        });
    }

    private async Task FadeRowAsync(Border row, int generation)
    {
        try { await row.FadeToAsync(_visibleOpacity, FadeDuration, Easing.CubicOut); }
        catch (Exception) { /* The row may have been recycled mid-fade. */ }
        if (IsCurrent(row, generation)) row.Opacity = _visibleOpacity;
    }

    private async Task FadeIconAsync(Image image, int generation)
    {
        image.Opacity = 0;
        try { await image.FadeToAsync(1, FadeDuration, Easing.CubicOut); }
        catch (Exception) { /* The image may have been recycled mid-fade. */ }
        if (ReferenceEquals(_icon, image) && generation == _generation) image.Opacity = 1;
    }

    private void CancelFallback() => _fallbackGeneration = -1;
    private bool IsCurrentIcon(Image image) => ReferenceEquals(_icon, image) && _row is not null;
    private bool IsCurrent(Border row, int generation) => ReferenceEquals(_row, row) && generation == _generation;

    private static string SourceKey(Image image) =>
        image.Source is UriImageSource uriSource ? uriSource.Uri?.AbsoluteUri ?? string.Empty : string.Empty;

    private static bool HasDecodedImage(Image image) =>
        image.Handler?.PlatformView is WinUIImage { Source: WinBitmapSource bitmap } &&
        bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0;

    private static Image? FindFirstImage(IVisualTreeElement parent)
    {
        foreach (var child in parent.GetVisualChildren())
        {
            if (child is Image image) return image;
            if (FindFirstImage(child) is { } nested) return nested;
        }

        return null;
    }
}
