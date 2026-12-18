namespace ForeverExiled.App.Views;

public partial class EconomyView : ContentView
{
    private const double UiScale = 1.15;

    public EconomyView()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    private void OnSizeChanged(object? sender, EventArgs e)
    {
        if (Width <= 0 || Height <= 0 || !double.IsFinite(Width) || !double.IsFinite(Height))
        {
            return;
        }

        var viewportWidth = Width;
        var viewportHeight = Height;
        var layoutWidth = viewportWidth / UiScale;
        var layoutHeight = viewportHeight / UiScale;
        if (Math.Abs(EconomyViewport.WidthRequest - viewportWidth) > 0.5)
        {
            EconomyViewport.WidthRequest = viewportWidth;
        }
        if (Math.Abs(EconomyViewport.HeightRequest - viewportHeight) > 0.5)
        {
            EconomyViewport.HeightRequest = viewportHeight;
        }
        if (Math.Abs(EconomyLayout.WidthRequest - layoutWidth) > 0.5)
        {
            EconomyLayout.WidthRequest = layoutWidth;
        }
        if (Math.Abs(EconomyLayout.HeightRequest - layoutHeight) > 0.5)
        {
            EconomyLayout.HeightRequest = layoutHeight;
        }
    }
}
