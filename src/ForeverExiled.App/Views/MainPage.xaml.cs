using System.ComponentModel;
using ForeverExiled.App.Diagnostics;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views.Controls;
using ForeverExiled.App.Models;
using ForeverExiled.App.Theming;
using WinAcrylicBrush = Microsoft.UI.Xaml.Media.AcrylicBrush;
using WinBorder = Microsoft.UI.Xaml.Controls.Border;
using WinColor = Windows.UI.Color;

namespace ForeverExiled.App.Views;

/// <summary>
/// The frame. Its code is the one thing that has to live at the frame's level rather than in a
/// screen: the jewel card a hovered combination opens.
///
/// It belongs here because the study hangs the card over the inspector — 14px right of the row it
/// describes, centred on it and pulled up when the row is near the foot of the screen. A card that
/// lived inside the main column would have to be clipped to it, and would paint under the panel
/// rather than over it.
/// </summary>
public partial class MainPage : ContentPage
{
    /// <summary>The study's gap between a hovered row and its card, enlarged with the cluster view.</summary>
    private const double CardGap = 16.1;

    /// <summary>How close to an edge the card may come.</summary>
    private const double Edge = 13.8;

    private readonly MainViewModel _viewModel;

    private ComboItem? _cardFor;

    private double _cardHeight = 380;

    /// <summary>The six paintings, keyed by the file the view model names.</summary>
    private readonly Dictionary<string, Image> _plates;

    /// <summary>The stylesheet's .45s plate transition.</summary>
    private const uint FadeMilliseconds = 450;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;

        // one painting per destination, all six loaded by the frame and never re-pointed
        _plates = new Dictionary<string, Image>(StringComparer.Ordinal)
        {
            ["plate_clusters.jpg"] = PlateClusters,
            ["plate_watchers.jpg"] = PlateWatchers,
            ["plate_rare.jpg"] = PlateRare,
            ["plate_flasks.jpg"] = PlateFlasks,
            ["plate_economy.jpg"] = PlateEconomy,
            ["plate_settings.jpg"] = PlateSettings,
        };

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>Stops listening to the shared view model before the window swaps in a fresh page.</summary>
    public void Detach()
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.ActivePlate))
        {
            CrossFadePlate();
        }
        else if (args.PropertyName == nameof(MainViewModel.IsVersionHistoryVisible)
                 && _viewModel.IsVersionHistoryVisible)
        {
            Dispatcher.Dispatch(ApplyVersionHistoryBlur);
        }
        else if (args.PropertyName == nameof(MainViewModel.IsToastVisible))
        {
            AnimateToast();
        }
        else if (args.PropertyName == nameof(MainViewModel.IsItemCardVisible))
        {
            AnimateItemCard();
        }
    }

    /// <summary>Brings the confirmation in from below; a hidden toast simply resets for the next one.</summary>
    private async void AnimateToast()
    {
        ToastHost.CancelAnimations();
        if (!_viewModel.IsToastVisible)
        {
            ToastHost.Opacity = 0;
            ToastHost.TranslationY = 10;
            return;
        }

        ToastHost.Opacity = 0;
        ToastHost.TranslationY = 10;
        try
        {
            await Task.WhenAll(
                ToastHost.FadeToAsync(1, 180, Easing.CubicOut),
                ToastHost.TranslateToAsync(0, 0, 220, Easing.CubicOut));
        }
        catch (Exception)
        {
            // torn down mid-entrance; leave the values the animation aimed for
        }

        if (_viewModel.IsToastVisible)
        {
            ToastHost.Opacity = 1;
            ToastHost.TranslationY = 0;
        }
    }

    /// <summary>Gives the hovered jewel card a short scale-and-fade entrance instead of a pop.</summary>
    private async void AnimateItemCard()
    {
        ItemCardHost.CancelAnimations();
        if (!_viewModel.IsItemCardVisible)
        {
            ItemCardHost.Opacity = 0;
            ItemCardHost.Scale = 0.97;
            return;
        }

        ItemCardHost.Opacity = 0;
        ItemCardHost.Scale = 0.97;
        try
        {
            await Task.WhenAll(
                ItemCardHost.FadeToAsync(1, 140, Easing.CubicOut),
                ItemCardHost.ScaleToAsync(1, 170, Easing.CubicOut));
        }
        catch (Exception)
        {
            // torn down mid-entrance; leave the values the animation aimed for
        }

        if (_viewModel.IsItemCardVisible)
        {
            ItemCardHost.Opacity = 1;
            ItemCardHost.Scale = 1;
        }
    }

    private void ApplyVersionHistoryBlur()
    {
        if (ReleaseNotesBackdrop.Handler?.PlatformView is not WinBorder backdrop)
        {
            return;
        }

        var themeBackground = ThemeManager.ColorOf("Bg");
        var tint = WinColor.FromArgb(255,
            ToByte(themeBackground.Red), ToByte(themeBackground.Green), ToByte(themeBackground.Blue));

        backdrop.Background = new WinAcrylicBrush
        {
            TintColor = tint,
            TintOpacity = 0.18,
            FallbackColor = WinColor.FromArgb(210,
                ToByte(themeBackground.Red), ToByte(themeBackground.Green), ToByte(themeBackground.Blue)),
        };
    }

    private static byte ToByte(float component) =>
        (byte)Math.Clamp((int)Math.Round(component * 255), 0, 255);

    /// <summary>Cross-fades the frame's plate to the destination now chosen.</summary>
    private async void CrossFadePlate()
    {
        var chosen = _viewModel.ActivePlate;

        // every painting is driven to its own opacity rather than a pair being faded: a second tab
        // change during a fade then corrects the layer the first one left half-way, instead of
        // leaving two plates sharing the room
        var running = new List<Task>(_plates.Count);
        foreach (var (name, plate) in _plates)
        {
            running.Add(plate.FadeToAsync(
                string.Equals(name, chosen, StringComparison.Ordinal) ? 1 : 0,
                FadeMilliseconds,
                Easing.CubicInOut));
        }

        try
        {
            await Task.WhenAll(running);
        }
        catch (Exception)
        {
            // a frame torn down mid-fade simply stops animating; the opacities it reached are the
            // ones it was heading for
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            _viewModel.StatusMessage = "Startup error: " + ex.Message;
        }

        // a font that did not reach the build renders in the system face without a word of
        // complaint; ask once, and let the footer say what the pixels cannot
        _viewModel.FontNote = await FontProbe.VerifyAsync();

        // the gem-tag table is embedded data read by name: if it did not load, every byline quietly
        // loses its tags. That happened once - the JSON is camelCase and the deserializer was not -
        // so the footer says when the table is empty instead of letting the line look merely short.
        if (GemTags.Count == 0 && _viewModel.StatusMessage.Length == 0)
        {
            _viewModel.StatusMessage = "gem tags missing";
        }
    }

    /// <summary>
    /// Opens (or moves) the jewel card beside a hovered row. The row's own rectangle arrives in page
    /// coordinates, so the card can sit outside the column the row lives in.
    /// </summary>
    public void ShowJewelCard(ComboItem item, Point rowOrigin, double rowWidth, double rowHeight)
    {
        // moving inside one row is not a new card: rebuild and re-measure only when the jewel changes
        if (!ReferenceEquals(item, _cardFor))
        {
            _cardFor = item;
            _viewModel.ShowItemCard(item.ItemCard, 0, 0);

            // the height is the card's own, measured once per jewel and remembered: measuring it
            // again on every crossing was a full layout pass per hover
            _cardHeight = JewelCardView.HeightFor(item.ItemCard);
        }

        var pageWidth = Width;
        var pageHeight = Height;

        var x = rowOrigin.X + rowWidth + CardGap;
        var y = rowOrigin.Y + ((rowHeight - _cardHeight) / 2);

        // no room to the right of the row (the inspector is there): the card takes the row's left
        if (pageWidth > 0 && x + ClusterJewelCard.CardWidth > pageWidth - Edge)
        {
            x = rowOrigin.X - ClusterJewelCard.CardWidth - CardGap;
        }

        if (pageWidth > 0)
        {
            x = Math.Clamp(x, Edge, Math.Max(Edge, pageWidth - ClusterJewelCard.CardWidth - Edge));
        }

        if (pageHeight > 0)
        {
            y = Math.Clamp(y, 64 + Edge, Math.Max(64 + Edge, pageHeight - 30 - _cardHeight - Edge));
        }

        _viewModel.MoveItemCard(x, y);
    }

    public void HideJewelCard()
    {
        _cardFor = null;
        _viewModel.HideItemCard();
    }
}
