using ForeverExiled.App.ViewModels;

namespace ForeverExiled.App.Views;

/// <summary>
/// The cluster screen's main column.
///
/// Its only code is the hover: the pointer over a combination asks the frame to hang the jewel card
/// beside that row. The frame is what positions it, because the card belongs over the inspector and
/// this view cannot draw outside its own column.
/// </summary>
public partial class ClusterView : ContentView
{
    public ClusterView() => InitializeComponent();

    private void OnJewelPointerEntered(object? sender, PointerEventArgs e) => ShowCard(sender, e);

    private void OnJewelPointerMoved(object? sender, PointerEventArgs e) => ShowCard(sender, e);

    private void OnJewelPointerExited(object? sender, PointerEventArgs e) => FindPage()?.HideJewelCard();

    private void ShowCard(object? sender, PointerEventArgs e)
    {
        var page = FindPage();
        if (page is null || sender is not View row || row.BindingContext is not ComboItem item)
        {
            return;
        }

        if (e.GetPosition(page) is not { } inPage || e.GetPosition(row) is not { } inRow)
        {
            page.HideJewelCard();
            return;
        }

        // the row's top-left in page coordinates: the pointer, less where it sits inside the row
        var origin = new Point(inPage.X - inRow.X, inPage.Y - inRow.Y);
        page.ShowJewelCard(item, origin, row.Width, row.Height);
    }

    private MainPage? FindPage()
    {
        Element? element = this;
        while (element is not null and not MainPage)
        {
            element = element.Parent;
        }

        return element as MainPage;
    }
}
