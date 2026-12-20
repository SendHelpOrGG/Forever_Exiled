using System.ComponentModel;
using ForeverExiled.App.Diagnostics;
using ForeverExiled.App.Services;
using ForeverExiled.App.ViewModels;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using WinUIImage = Microsoft.UI.Xaml.Controls.Image;
using WinBitmapSource = Microsoft.UI.Xaml.Media.Imaging.BitmapSource;

namespace ForeverExiled.App.Behaviors;

/// <summary>Reveals a recycled Market row after its item icon decodes, with optional motion.</summary>
public sealed class MarketRowImageRevealBehavior : Behavior<Border>
{
    private const uint FadeDuration = 180;
    private const uint FlowDuration = 560;
    private const double FlowOffset = 13;
    private const double LandingOffset = -1;
    private const double LandingScale = 1.003;
    private const double StartingScale = 0.992;
    private const double LandingKeyframe = 0.68;
    private const double RippleStepMilliseconds = 54;
    private const int MaxRippleIndex = 9;
    private const string FlowAnimationName = "MarketRowContinuousFlow";
    private static readonly TimeSpan LoadFallbackDelay = TimeSpan.FromMilliseconds(2500);

    private Border? _row;
    private Border? _iconFrame;
    private Image? _icon;
    private string _readySource = string.Empty;
    private string _pendingSource = string.Empty;
    private double _visibleOpacity = 1;
    private double _originalHeightRequest = -1;
    private double _originalTranslationY;
    private double _originalScale = 1;
    private double _naturalHeight;
    private Thickness _originalMargin;
    private int _generation;
    private int _fallbackGeneration = -1;
    private bool _loading;
    private bool _revealed;
    private bool _initialized;
    private bool _slotCollapsed;
    private bool _needsSlotMeasure = true;
#if DEBUG
    private bool _diagnosticsLoaded;
    private bool _diagnosticFlowActive;
#endif

    protected override void OnAttachedTo(Border bindable)
    {
        base.OnAttachedTo(bindable);
        _row = bindable;
        _visibleOpacity = bindable.Opacity;
        _originalHeightRequest = bindable.HeightRequest;
        _originalMargin = bindable.Margin;
        _originalTranslationY = bindable.TranslationY;
        _originalScale = bindable.Scale;
        bindable.Opacity = 0;
        bindable.Loaded += OnLoaded;
#if DEBUG
        bindable.Unloaded += OnUnloaded;
#endif
        bindable.BindingContextChanged += OnBindingContextChanged;
#if DEBUG
        MarketPerformanceDiagnostics.RowAttached();
#endif
        AttachIcon();
    }

    protected override void OnDetachingFrom(Border bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.Loaded -= OnLoaded;
#if DEBUG
        bindable.Unloaded -= OnUnloaded;
#endif
        bindable.BindingContextChanged -= OnBindingContextChanged;
#if DEBUG
        if (_diagnosticsLoaded)
        {
            _diagnosticsLoaded = false;
            MarketPerformanceDiagnostics.RowUnloaded();
        }
        MarketPerformanceDiagnostics.RowDetached();
#endif
        Reset();
        DetachIcon();
        bindable.HeightRequest = _originalHeightRequest;
        bindable.Margin = _originalMargin;
        bindable.TranslationY = _originalTranslationY;
        bindable.Scale = _originalScale;
        bindable.Opacity = _visibleOpacity;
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
        AttachIcon();
        PrepareCollapsedSlot();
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
            PrepareCollapsedSlot();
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
        if (!_revealed) PrepareCollapsedSlot();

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
        _needsSlotMeasure = true;
        if (_row is { } row)
        {
#if DEBUG
            StopDiagnosticFlow(canceled: true);
#endif
            row.CancelAnimations();
            row.Opacity = 0;
            row.TranslationY = _originalTranslationY;
            row.Scale = _originalScale;
            if (MarketRowMotionOptions.AnimationsEnabled && _naturalHeight > 0)
            {
                CollapseSlot(row);
            }
            else
            {
                row.HeightRequest = _originalHeightRequest;
                row.Margin = _originalMargin;
                _slotCollapsed = false;
            }
        }

        if (_icon is { } image)
        {
            image.CancelAnimations();
            image.Opacity = 0;
        }

        if (_iconFrame is not null) _iconFrame.Opacity = 1;
    }

    private bool PrepareCollapsedSlot()
    {
        if (_row is not { } row || row.BindingContext is not EconomyMarketRow) return false;
        if (!MarketRowMotionOptions.AnimationsEnabled)
        {
            row.HeightRequest = _originalHeightRequest;
            row.Margin = _originalMargin;
            _naturalHeight = 0;
            _slotCollapsed = false;
            _needsSlotMeasure = false;
            return false;
        }

        if (_slotCollapsed && !_needsSlotMeasure) return true;

        var previousHeightRequest = row.HeightRequest;
        var previousMargin = row.Margin;
        var measuredHeight = 0d;
        try
        {
            // Temporarily restore natural layout constraints so a recycled row can be measured for
            // its new binding context before its slot is collapsed again.
            row.HeightRequest = _originalHeightRequest;
            row.Margin = _originalMargin;
            var width = row.Width > 0 && double.IsFinite(row.Width) ? row.Width : 1200d;
            measuredHeight = row.Measure(width, double.PositiveInfinity).Height;
            if (measuredHeight <= 0 && row.Height > 0) measuredHeight = row.Height;
        }
        catch (Exception)
        {
            measuredHeight = row.Height;
        }
        finally
        {
            row.HeightRequest = previousHeightRequest;
            row.Margin = previousMargin;
        }

        if (measuredHeight <= 0 || !double.IsFinite(measuredHeight))
        {
            measuredHeight = _naturalHeight;
        }

        _needsSlotMeasure = false;
        if (measuredHeight <= 0 || !double.IsFinite(measuredHeight))
        {
            _slotCollapsed = false;
            return false;
        }

        _naturalHeight = measuredHeight;
        CollapseSlot(row);
        return true;
    }

    private void CollapseSlot(Border row)
    {
#if DEBUG
        StopDiagnosticFlow(canceled: true);
#endif
        row.CancelAnimations();
        row.HeightRequest = 0;
        row.Margin = new Thickness(_originalMargin.Left, 0, _originalMargin.Right, 0);
        row.Opacity = 0;
        row.TranslationY = _originalTranslationY;
        row.Scale = _originalScale;
        _slotCollapsed = true;
    }

    private void HideUntilReady()
    {
        if (_row is not { } row) return;
        if (_revealed)
        {
            _revealed = false;
            _generation++;
            CancelFallback();
#if DEBUG
            StopDiagnosticFlow(canceled: true);
#endif
            row.CancelAnimations();
        }

        if (!_slotCollapsed || !MarketRowMotionOptions.AnimationsEnabled) PrepareCollapsedSlot();
        if (MarketRowMotionOptions.AnimationsEnabled && _naturalHeight > 0)
        {
            CollapseSlot(row);
        }
        else
        {
            row.HeightRequest = _originalHeightRequest;
            row.Margin = _originalMargin;
            row.Opacity = 0;
            row.TranslationY = _originalTranslationY;
            row.Scale = _originalScale;
        }

        if (_icon is not null) _icon.Opacity = 0;
        if (_iconFrame is not null) _iconFrame.Opacity = 1;
    }

    private void Reveal(bool iconReady)
    {
        if (_row is not { } row) return;
        if (!_slotCollapsed && !_revealed) PrepareCollapsedSlot();

        if (iconReady)
        {
            if (_iconFrame is not null) _iconFrame.Opacity = 1;
            if (_icon is { } image)
            {
                if (_revealed && image.Opacity < 1 && MarketRowMotionOptions.AnimationsEnabled)
                    _ = FadeIconAsync(image, _generation);
                else if (!_revealed || !MarketRowMotionOptions.AnimationsEnabled)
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
        if (!MarketRowMotionOptions.AnimationsEnabled)
        {
            ShowWithoutMotion(row);
            return;
        }

        if (_slotCollapsed && _naturalHeight > 0)
        {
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
        else
        {
            _ = FadeRowAsync(row, generation);
        }
    }

    private void StartRevealAnimation(Border row, int generation)
    {
        if (!IsCurrent(row, generation) || !_revealed) return;
        if (!MarketRowMotionOptions.AnimationsEnabled)
        {
            ShowWithoutMotion(row);
            return;
        }

        if (!_slotCollapsed || _naturalHeight <= 0 || !double.IsFinite(_naturalHeight))
        {
            _ = FadeRowAsync(row, generation);
            return;
        }

        // Expand the sorted slot once. Animating layout size every frame repeatedly measures the
        // virtualized CollectionView; only render transforms run for the rest of the ripple.
        row.HeightRequest = _naturalHeight;
        row.Margin = _originalMargin;
        _slotCollapsed = false;
        row.Opacity = 0;
        row.TranslationY = _originalTranslationY + FlowOffset;
        row.Scale = _originalScale * StartingScale;

        var animation = new Animation(progress =>
        {
            progress = Math.Clamp(progress, 0, 1);
            var landingProgress = progress <= LandingKeyframe
                ? Easing.CubicOut.Ease(progress / LandingKeyframe)
                : Easing.CubicOut.Ease((progress - LandingKeyframe) / (1 - LandingKeyframe));
            var landingOffset = progress <= LandingKeyframe
                ? FlowOffset + (LandingOffset - FlowOffset) * landingProgress
                : LandingOffset * (1 - landingProgress);
            var scale = progress <= LandingKeyframe
                ? StartingScale + (LandingScale - StartingScale) * landingProgress
                : LandingScale + (1 - LandingScale) * landingProgress;
            var opacityProgress = Easing.CubicOut.Ease(Math.Clamp(progress / LandingKeyframe, 0, 1));

            row.Opacity = _visibleOpacity * opacityProgress;
            row.TranslationY = _originalTranslationY + landingOffset;
            row.Scale = _originalScale * scale;
        });
#if DEBUG
        StopDiagnosticFlow(canceled: true);
        _diagnosticFlowActive = true;
        MarketPerformanceDiagnostics.FlowStarted(
            row.BindingContext is EconomyMarketRow marketRow ? marketRow.MarketListIndex : -1);
#endif
        animation.Commit(row, FlowAnimationName, rate: 16, length: FlowDuration, easing: Easing.Linear,
            finished: (_, canceled) =>
            {
#if DEBUG
                StopDiagnosticFlow(canceled);
#endif
                if (!IsCurrent(row, generation)) return;
                RestoreExpandedSlot(row);
                if (canceled && !_revealed) row.Opacity = 0;
            });
    }

    private void ShowWithoutMotion(Border row)
    {
        row.HeightRequest = _originalHeightRequest;
        row.Margin = _originalMargin;
        RestoreExpandedSlot(row);
    }

    private void RestoreExpandedSlot(Border row)
    {
        row.Opacity = _visibleOpacity;
        row.TranslationY = _originalTranslationY;
        row.Scale = _originalScale;
        _slotCollapsed = false;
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
        if (IsCurrent(row, generation))
        {
            row.Opacity = _visibleOpacity;
            row.TranslationY = _originalTranslationY;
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

    private static TimeSpan RippleDelay(object? bindingContext)
    {
        var index = bindingContext is EconomyMarketRow marketRow ? marketRow.MarketListIndex : 0;
        var stagger = Math.Clamp(index, 0, MaxRippleIndex) * RippleStepMilliseconds;
        return TimeSpan.FromMilliseconds(stagger);
    }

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
