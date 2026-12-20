using System.ComponentModel;
using ForeverExiled.App.Diagnostics;
using ForeverExiled.App.Services;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views.Controls;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using WinUIImage = Microsoft.UI.Xaml.Controls.Image;
using WinBitmapSource = Microsoft.UI.Xaml.Media.Imaging.BitmapSource;

namespace ForeverExiled.App.Behaviors;

/// <summary>Reveals decoded Market rows with a small, bounded opacity-only ripple.</summary>
public sealed class MarketRowImageRevealBehavior : Behavior<Border>
{
    private const uint FadeDuration = 180;
    private const uint RiseDuration = 260;
    private const double RiseOffset = 8;
    private const double RippleStepMilliseconds = 24;
    private const int MaxAnimatedRows = 8;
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
    private bool _animating;
    private bool _initialized;
#if DEBUG
    private bool _diagnosticsLoaded;
    private bool _diagnosticFlowActive;
#endif

    protected override void OnAttachedTo(Border bindable)
    {
        base.OnAttachedTo(bindable);
        _row = bindable;
        _visibleOpacity = bindable.Opacity;
        bindable.Loaded += OnLoaded;
#if DEBUG
        bindable.Unloaded += OnUnloaded;
        MarketPerformanceDiagnostics.RowAttached();
#endif
        bindable.BindingContextChanged += OnBindingContextChanged;
        PrepareRow();
    }

    protected override void OnDetachingFrom(Border bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.Loaded -= OnLoaded;
#if DEBUG
        bindable.Unloaded -= OnUnloaded;
        if (_diagnosticsLoaded)
        {
            _diagnosticsLoaded = false;
            MarketPerformanceDiagnostics.RowUnloaded();
        }
        MarketPerformanceDiagnostics.RowDetached();
#endif
        bindable.BindingContextChanged -= OnBindingContextChanged;
        ResetReveal(hideRow: false);
        DetachIcon();
        bindable.Opacity = _visibleOpacity;
        bindable.TranslationY = 0;
        _row = null;
    }

    private void OnLoaded(object? sender, EventArgs args)
    {
#if DEBUG
        if (!_diagnosticsLoaded)
        {
            _diagnosticsLoaded = true;
            MarketPerformanceDiagnostics.RowLoaded();
        }
#endif
        if (!ShouldAnimateRow()) return;
        AttachIcon();
        Reconcile(allowUntrackedImage: !_initialized);
        _initialized |= _row?.BindingContext is not null;
    }

#if DEBUG
    private void OnUnloaded(object? sender, EventArgs args)
    {
        if (_diagnosticsLoaded)
        {
            _diagnosticsLoaded = false;
            MarketPerformanceDiagnostics.RowUnloaded();
        }
    }
#endif

    private void OnBindingContextChanged(object? sender, EventArgs args)
    {
        if (_row is not { } row) return;
        if (!ShouldAnimateRow())
        {
            // Rows past the animated batch (or with row motion off) appear at once. They never
            // wait for an icon decode, subscribe to the image, or queue dispatcher work, so
            // recycling and filtering do not add per-row overhead to the scroll.
            ShowImmediate(row);
            return;
        }

        BeginAnimatedReveal(row);
    }

    private void PrepareRow()
    {
        if (_row is not { } row) return;
        if (!ShouldAnimateRow())
        {
            ShowImmediate(row);
            return;
        }

        BeginAnimatedReveal(row);
    }

    private void BeginAnimatedReveal(Border row)
    {
        ResetReveal(hideRow: true);
        var generation = _generation;
        row.Dispatcher.Dispatch(() =>
        {
            if (!IsCurrent(row, generation)) return;
            if (!ShouldAnimateRow())
            {
                ShowImmediate(row);
                return;
            }
            AttachIcon();
            Reconcile(allowUntrackedImage: !_initialized);
            _initialized = true;
        });
    }

    private void ShowImmediate(Border row)
    {
        ResetReveal(hideRow: false);
        DetachIcon();
        row.Opacity = _visibleOpacity;
        row.TranslationY = 0;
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
            if (!IsCurrent(row, generation)) return;
            if (!ShouldAnimateRow())
            {
                ShowImmediate(row);
                return;
            }
            Reconcile(allowUntrackedImage: !_initialized);
        });
    }

    private void OnLoadingChanged(Image image, string source, bool isLoading)
    {
        if (!ReferenceEquals(_icon, image) || SourceKey(image) != source ||
            _row?.BindingContext is not EconomyMarketRow)
            return;
        if (_row is not { } row) return;
        if (!ShouldAnimateRow())
        {
            ShowImmediate(row);
            return;
        }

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
        if (!ShouldAnimateRow())
        {
            if (_row is { } immediateRow) ShowImmediate(immediateRow);
            return;
        }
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

    private void ResetReveal(bool hideRow)
    {
        _generation++;
        CancelFallback();
        _revealed = false;
        _loading = false;
        _pendingSource = string.Empty;
#if DEBUG
        StopDiagnosticFlow(canceled: true);
#endif
        if (_row is { } row)
        {
            if (_animating || hideRow) row.CancelAnimations();
            _animating = false;
            row.TranslationY = hideRow ? RiseOffset : 0;
            if (hideRow) row.Opacity = 0;
        }

        if (_icon is { } image)
        {
            if (hideRow) image.CancelAnimations();
            if (hideRow) image.Opacity = 0;
        }

        if (_iconFrame is not null && hideRow) _iconFrame.Opacity = 1;
    }

    private void HideUntilReady()
    {
        if (_row is not { } row) return;
        if (!ShouldAnimateRow())
        {
            ShowImmediate(row);
            return;
        }
        if (_revealed)
        {
            _revealed = false;
            _generation++;
            CancelFallback();
#if DEBUG
            StopDiagnosticFlow(canceled: true);
#endif
            if (_animating) row.CancelAnimations();
            _animating = false;
        }

        // Only opacity and a small render translation change, so decoding an icon cannot trigger
        // CollectionView measurement or move neighboring rows.
        row.Opacity = 0;
        row.TranslationY = RiseOffset;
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
                if (_revealed && image.Opacity < 1 && ShouldAnimateRow())
                    _ = FadeIconAsync(image, _generation);
                else
                    image.Opacity = 1;
            }
        }
        else
        {
            if (_icon is not null) _icon.Opacity = 0;
            if (_iconFrame is not null) _iconFrame.Opacity = 0;
        }

        if (_revealed) return;
        _revealed = true;
        var generation = _generation;
        if (!ShouldAnimateRow())
        {
            ShowWithoutMotion(row);
            return;
        }

        var delay = RippleDelay(row.BindingContext);
        if (delay <= TimeSpan.Zero)
        {
            StartRevealAnimation(row, generation);
        }
        else
        {
            row.Dispatcher.DispatchDelayed(delay, () =>
            {
                if (IsCurrent(row, generation) && _revealed)
                {
                    StartRevealAnimation(row, generation);
                }
            });
        }
    }

    private void StartRevealAnimation(Border row, int generation)
    {
        if (!IsCurrent(row, generation) || !_revealed) return;
        if (!ShouldAnimateRow())
        {
            ShowWithoutMotion(row);
            return;
        }

        _ = FadeRowAsync(row, generation);
    }

    private void ShowWithoutMotion(Border row)
    {
        row.Opacity = _visibleOpacity;
        row.TranslationY = 0;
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
#if DEBUG
        if (!IsCurrent(row, generation)) return;
        _diagnosticFlowActive = true;
        MarketPerformanceDiagnostics.FlowStarted(
            row.BindingContext is EconomyMarketRow marketRow ? marketRow.MarketListIndex : -1);
#endif
        _animating = true;
        try
        {
            await Task.WhenAll(
                row.FadeToAsync(_visibleOpacity, FadeDuration, Easing.CubicOut),
                row.TranslateToAsync(0, 0, RiseDuration, Easing.CubicOut));
        }
        catch (Exception)
        {
            // The row may have been recycled or its animation canceled while the fade was running.
        }
#if DEBUG
        if (IsCurrent(row, generation)) StopDiagnosticFlow(canceled: false);
#endif
        if (IsCurrent(row, generation))
        {
            _animating = false;
            row.Opacity = _visibleOpacity;
            row.TranslationY = 0;
        }
    }

    private async Task FadeIconAsync(Image image, int generation)
    {
        image.Opacity = 0;
        try { await image.FadeToAsync(1, FadeDuration, Easing.CubicOut); }
        catch (Exception) { /* The image may have been recycled mid-fade. */ }
        if (ReferenceEquals(_icon, image) && generation == _generation) image.Opacity = 1;
    }

#if DEBUG
    private void StopDiagnosticFlow(bool canceled)
    {
        if (!_diagnosticFlowActive) return;
        _diagnosticFlowActive = false;
        MarketPerformanceDiagnostics.FlowFinished(canceled);
    }
#endif

    private void CancelFallback() => _fallbackGeneration = -1;

    private bool IsCurrent(Border row, int generation) =>
        ReferenceEquals(_row, row) && generation == _generation;

    private bool ShouldAnimateRow() =>
        MarketRowMotionOptions.AnimationsEnabled &&
        _row?.BindingContext is EconomyMarketRow marketRow &&
        marketRow.MarketListIndex < MaxAnimatedRows;

    private static TimeSpan RippleDelay(object? bindingContext)
    {
        var index = bindingContext is EconomyMarketRow marketRow ? marketRow.MarketListIndex : 0;
        return TimeSpan.FromMilliseconds(Math.Clamp(index, 0, MaxAnimatedRows - 1) * RippleStepMilliseconds);
    }

    private static string SourceKey(Image image)
    {
        if (image is CachedIcon cachedIcon)
        {
            return cachedIcon.ImageUrl;
        }

        return image.Source is UriImageSource uriSource ? uriSource.Uri?.AbsoluteUri ?? string.Empty : string.Empty;
    }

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
