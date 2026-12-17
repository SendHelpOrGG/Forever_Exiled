using Microsoft.Maui.Graphics;

namespace ForeverExiled.App.Views.Controls;

/// <summary>A tiny dependency-free hourly trend line for the Market table.</summary>
public sealed class SparklineView : GraphicsView
{
    public static readonly BindableProperty ValuesProperty = BindableProperty.Create(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(SparklineView), Array.Empty<double>(),
        propertyChanged: (bindable, _, _) => ((SparklineView)bindable).Invalidate());

    public static readonly BindableProperty ChangePercentProperty = BindableProperty.Create(
        nameof(ChangePercent), typeof(double), typeof(SparklineView), 0d,
        propertyChanged: (bindable, _, _) => ((SparklineView)bindable).Invalidate());

    public static readonly BindableProperty PositiveColorProperty = BindableProperty.Create(
        nameof(PositiveColor), typeof(Color), typeof(SparklineView), Colors.LightGreen,
        propertyChanged: (bindable, _, _) => ((SparklineView)bindable).Invalidate());

    public static readonly BindableProperty NegativeColorProperty = BindableProperty.Create(
        nameof(NegativeColor), typeof(Color), typeof(SparklineView), Colors.IndianRed,
        propertyChanged: (bindable, _, _) => ((SparklineView)bindable).Invalidate());

    public static readonly BindableProperty NeutralColorProperty = BindableProperty.Create(
        nameof(NeutralColor), typeof(Color), typeof(SparklineView), Colors.LightGray,
        propertyChanged: (bindable, _, _) => ((SparklineView)bindable).Invalidate());

    public IReadOnlyList<double> Values
    {
        get => (IReadOnlyList<double>)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double ChangePercent
    {
        get => (double)GetValue(ChangePercentProperty);
        set => SetValue(ChangePercentProperty, value);
    }

    public Color PositiveColor
    {
        get => (Color)GetValue(PositiveColorProperty);
        set => SetValue(PositiveColorProperty, value);
    }

    public Color NegativeColor
    {
        get => (Color)GetValue(NegativeColorProperty);
        set => SetValue(NegativeColorProperty, value);
    }

    public Color NeutralColor
    {
        get => (Color)GetValue(NeutralColorProperty);
        set => SetValue(NeutralColorProperty, value);
    }

    public SparklineView()
    {
        Drawable = new SparklineDrawable(this);
        HeightRequest = 30;
        WidthRequest = 112;
        InputTransparent = true;
    }

    private sealed class SparklineDrawable(SparklineView owner) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            var points = owner.Values
                .Where(value => value > 0 && double.IsFinite(value))
                .ToArray();
            if (points.Length == 0 || dirtyRect.Width <= 0 || dirtyRect.Height <= 0)
            {
                return;
            }

            var low = points.Min();
            var high = points.Max();
            var spread = Math.Max(high - low, Math.Abs(high) * 0.002);
            var color = owner.ChangePercent < 0
                ? owner.NegativeColor
                : owner.ChangePercent > 0
                    ? owner.PositiveColor
                    : owner.NeutralColor;
            var left = dirtyRect.Left + 1;
            var right = dirtyRect.Right - 1;
            var top = dirtyRect.Top + 2;
            var bottom = dirtyRect.Bottom - 2;
            var path = new PathF();
            for (var index = 0; index < points.Length; index++)
            {
                var x = points.Length == 1
                    ? (left + right) / 2
                    : left + (right - left) * index / (points.Length - 1);
                var y = bottom - (float)((points[index] - low) / spread) * (bottom - top);
                if (index == 0)
                {
                    path.MoveTo(x, y);
                }
                else
                {
                    path.LineTo(x, y);
                }
            }

            canvas.StrokeColor = color;
            canvas.StrokeSize = 1.5f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.DrawPath(path);

            if (points.Length > 1)
            {
                var area = new PathF();
                var firstX = left;
                var lastX = right;
                var firstY = bottom - (float)((points[0] - low) / spread) * (bottom - top);
                var lastY = bottom - (float)((points[^1] - low) / spread) * (bottom - top);
                area.MoveTo(firstX, bottom);
                area.LineTo(firstX, firstY);
                for (var index = 1; index < points.Length; index++)
                {
                    var x = left + (right - left) * index / (points.Length - 1);
                    var y = bottom - (float)((points[index] - low) / spread) * (bottom - top);
                    area.LineTo(x, y);
                }
                area.LineTo(lastX, bottom);
                area.Close();
                canvas.FillColor = color.WithAlpha(0.12f);
                canvas.FillPath(area);
            }
        }
    }
}
