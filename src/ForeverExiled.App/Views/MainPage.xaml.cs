using System.ComponentModel;
using ForeverExiled.App.ViewModels;
using ForeverExiled.App.Views.Controls;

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
    /// <summary>The study's gap between a hovered row and its card.</summary>
    private const double CardGap = 14;

    /// <summary>How close to an edge the card may come.</summary>
    private const double Edge = 12;

    private readonly MainViewModel _viewModel;

    private ComboItem? _cardFor;

    private double _cardHeight = 380;

    /// <summary>Counts plate changes, so a fade overtaken by a newer one cannot settle the layers.</summary>
    private int _plateEpoch;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;

        // the study's cross-fade: the arriving painting fades in over the outgoing one in 450ms
        PlateBack.Source = _viewModel.ActivePlate;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.ActivePlate))
        {
            CrossFadePlate();
        }
    }

    /// <summary>Cross-fades the frame's plate to the destination now chosen.</summary>
    private async void CrossFadePlate()
    {
        var epoch = ++_plateEpoch;
        var source = _viewModel.ActivePlate;

        PlateFront.Source = source;
        PlateFront.Opacity = 0;
        await PlateFront.FadeToAsync(1, 450, Easing.CubicInOut);

        if (epoch != _plateEpoch)
        {
            // a second change arrived during the fade and owns the layers now; it will settle them
            return;
        }

        // the arriving plate becomes the resting one, so the next change fades from it
        PlateBack.Source = source;
        PlateFront.Source = null;
        PlateFront.Opacity = 0;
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
            _cardHeight = MeasureCard();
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

    /// <summary>The card's real height: three notables and their lines are far taller than a guess.</summary>
    private double MeasureCard()
    {
        if (ItemCardHost.Content is not VisualElement card)
        {
            return 380;
        }

        var measured = card.Measure(ClusterJewelCard.CardWidth, double.PositiveInfinity);
        return measured.Height > 0 ? measured.Height : 380;
    }
}
