using ForeverExiled.App.ViewModels;

namespace ForeverExiled.App.Views;

/// <summary>
/// The cluster screen's main column. Its only code is the hover card: the jewel under the pointer
/// opens as a floating item card, placed against the column's own edges so it never runs off.
/// </summary>
public partial class ClusterView : ContentView
{
    private const double CardOffsetX = 18;
    private const double CardOffsetY = 14;
    private const double CardWidth = 348;
    private const double CardHeightFallback = 380;

    /// <summary>Which jewel the card is currently built for, and how tall that card measured.</summary>
    private ComboItem? _hovered;

    private double _cardHeight;

    public ClusterView() => InitializeComponent();

    private void OnJewelPointerEntered(object? sender, PointerEventArgs e) => ShowCard(sender, e);

    private void OnJewelPointerMoved(object? sender, PointerEventArgs e) => ShowCard(sender, e);

    private void OnJewelPointerExited(object? sender, PointerEventArgs e)
    {
        _hovered = null;
        (BindingContext as MainViewModel)?.HideItemCard();
    }

    private void ShowCard(object? sender, PointerEventArgs e)
    {
        if (sender is not View { BindingContext: ComboItem item } || BindingContext is not MainViewModel viewModel)
        {
            return;
        }

        if (e.GetPosition(ClusterRoot) is not { } point)
        {
            viewModel.HideItemCard();
            return;
        }

        // only a new jewel needs the card rebuilt and re-measured; moving within a row must not
        // rebuild it
        if (!ReferenceEquals(item, _hovered))
        {
            _hovered = item;
            viewModel.ShowItemCard(item.ItemCard, 0, 0);
            _cardHeight = MeasureCard();
        }

        var x = ItemCardPlacement.Place(point.X, CardOffsetX, ClusterRoot.Width, CardWidth);
        var y = ItemCardPlacement.PlaceVertical(point.Y, CardOffsetY, ClusterRoot.Height, _cardHeight);
        viewModel.MoveItemCard(x, y);
    }

    /// <summary>
    /// The card's real height: a jewel with three notables and their descriptions is far taller
    /// than any fixed guess, and guessing short is what pushed the foot of the card off screen.
    /// </summary>
    private double MeasureCard()
    {
        if (ItemCardHost.Content is VisualElement card)
        {
            var measured = card.Measure(CardWidth, double.PositiveInfinity);
            if (measured.Height > 0)
            {
                return measured.Height;
            }
        }

        return CardHeightFallback;
    }
}
