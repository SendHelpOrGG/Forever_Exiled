using ForeverExiled.App.ViewModels;
using Microsoft.Maui.Dispatching;

namespace ForeverExiled.App.Views;

/// <summary>
/// The cluster screen's main column.
///
/// Its only code is the hover: the pointer over a combination asks the frame to hang the jewel card
/// beside that row. The frame is what positions it, because the card belongs over the inspector and
/// this view cannot draw outside its own column.
///
/// The card is not built the moment a row is entered. A pointer dragged down the list crosses ten or
/// thirteen rows in a few hundred milliseconds, and each crossing used to build a whole card — head,
/// eight labels, the tag row, the art, a border carrying a 90px shadow — and measure it. That is the
/// freeze that came with moving the pointer quickly. A rest of about a tenth of a second builds
/// nothing at all, and a hand that stops on a row gets the card as fast as it ever did. Leaving a row
/// waits as well, so crossing a 6px gap between rows does not blink the card out and back.
///
/// Moving inside a row does no work: the card is placed from the row's own rectangle, which does not
/// change while the pointer is inside it.
/// </summary>
public partial class ClusterView : ContentView
{
    /// <summary>How long the pointer rests on a row before its jewel card is built.</summary>
    private const int HoverDelayMs = 120;

    /// <summary>How long the card stays up after the pointer leaves a row, waiting for the next one.</summary>
    private const int HideDelayMs = 90;

    private IDispatcherTimer? _hoverTimer;
    private IDispatcherTimer? _hideTimer;

    /// <summary>The row whose card is waiting for the delay, with where it sat when the pointer last moved.</summary>
    private ComboItem? _pending;
    private Point _pendingOrigin;
    private double _pendingWidth;
    private double _pendingHeight;

    /// <summary>The row whose card is on screen, so a pointer moving inside it does nothing.</summary>
    private ComboItem? _shown;

    public ClusterView() => InitializeComponent();

    private void OnJewelPointerEntered(object? sender, PointerEventArgs e) => Track(sender, e);

    private void OnJewelPointerMoved(object? sender, PointerEventArgs e) => Track(sender, e);

    private void OnJewelPointerExited(object? sender, PointerEventArgs e)
    {
        _pending = null;
        _hoverTimer?.Stop();
        _hideTimer ??= Hidden();

        if (_shown is not null)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    private void Track(object? sender, PointerEventArgs e)
    {
        var page = FindPage();
        if (page is null || sender is not View row || row.BindingContext is not ComboItem item)
        {
            return;
        }

        if (e.GetPosition(page) is not { } inPage || e.GetPosition(row) is not { } inRow)
        {
            OnJewelPointerExited(sender, e);
            return;
        }

        _hideTimer?.Stop();

        // the row's top-left in page coordinates: the pointer, less where it sits inside the row
        var origin = new Point(inPage.X - inRow.X, inPage.Y - inRow.Y);

        if (ReferenceEquals(item, _shown))
        {
            // already up and the row has not moved: following the pointer would be a translation of
            // the same card to the same place, once per pointer event
            if (origin == _pendingOrigin)
            {
                return;
            }

            _pendingOrigin = origin;
            page.ShowJewelCard(item, origin, row.Width, row.Height);
            return;
        }

        if (ReferenceEquals(item, _pending))
        {
            // still on the same row, just further along it — the clock keeps running
            _pendingOrigin = origin;
            _pendingWidth = row.Width;
            _pendingHeight = row.Height;
            return;
        }

        _pending = item;
        _pendingOrigin = origin;
        _pendingWidth = row.Width;
        _pendingHeight = row.Height;
        Restart();
    }

    private void Restart()
    {
        if (_hoverTimer is null)
        {
            _hoverTimer = Dispatcher.CreateTimer();
            _hoverTimer.Interval = TimeSpan.FromMilliseconds(HoverDelayMs);
            _hoverTimer.IsRepeating = false;
            _hoverTimer.Tick += OnHoverDue;
        }

        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void OnHoverDue(object? sender, EventArgs e)
    {
        _hoverTimer?.Stop();

        if (_pending is not { } item || FindPage() is not { } page)
        {
            return;
        }

        _shown = item;
        _hideTimer?.Stop();
        page.ShowJewelCard(item, _pendingOrigin, _pendingWidth, _pendingHeight);
    }

    private IDispatcherTimer Hidden()
    {
        var timer = Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(HideDelayMs);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _shown = null;
            _pending = null;
            FindPage()?.HideJewelCard();
        };

        return timer;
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
