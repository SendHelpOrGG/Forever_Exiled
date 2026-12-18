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

        var layoutWidth = Width / UiScale;
        var layoutHeight = Height / UiScale;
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
