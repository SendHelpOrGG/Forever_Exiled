using Microsoft.Maui.Layouts;

namespace ForeverExiled.App.Views.Controls;

/// <summary>
/// A row-wrapping panel that arranges every child at its own measured size.
///
/// The picker was a <see cref="FlexLayout"/> with <c>Wrap="Wrap"</c>, and the tiles came out about a
/// third of their 34px: the stroke drew as an arch with no bottom edge and every gem looked chopped.
/// Pinning <c>AlignItems</c> and <c>AlignContent</c> to Start did not change it, because the problem
/// is not which alignment the flex line uses - it is that a flex line's cross size comes from the
/// container rather than from the children, so items with a fixed height are arranged into a share
/// of the height that is actually theirs.
///
/// This panel does the arithmetic the design does: measure each child with the available width and
/// unconstrained height, break the line when the next child does not fit, and arrange each child at
/// the size it asked for. Its height is the sum of the lines it produced, so a wrapped row inside a
/// ScrollView reports the height it really needs.
/// </summary>
public sealed class WrapPanel : Layout
{
    public static readonly BindableProperty RowSpacingProperty = BindableProperty.Create(
        nameof(RowSpacing), typeof(double), typeof(WrapPanel), 0d,
        propertyChanged: (bindable, _, _) => ((WrapPanel)bindable).InvalidateMeasure());

    public static readonly BindableProperty ColumnSpacingProperty = BindableProperty.Create(
        nameof(ColumnSpacing), typeof(double), typeof(WrapPanel), 0d,
        propertyChanged: (bindable, _, _) => ((WrapPanel)bindable).InvalidateMeasure());

    /// <summary>Vertical gap between lines.</summary>
    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>Horizontal gap between two children on one line.</summary>
    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    protected override ILayoutManager CreateLayoutManager() => new WrapPanelManager(this);
}

/// <summary>The arithmetic behind <see cref="WrapPanel"/>: measure at natural size, wrap, arrange.</summary>
internal sealed class WrapPanelManager : ILayoutManager
{
    private readonly WrapPanel _panel;

    public WrapPanelManager(WrapPanel panel) => _panel = panel;

    public Size Measure(double widthConstraint, double heightConstraint)
    {
        var padding = _panel.Padding;
        var available = double.IsInfinity(widthConstraint)
            ? double.PositiveInfinity
            : Math.Max(0, widthConstraint - padding.HorizontalThickness);

        var lineUsed = 0d;
        var lineHeight = 0d;
        var widest = 0d;
        var height = 0d;

        foreach (var child in _panel.Children)
        {
            if (IsHidden(child))
            {
                continue;
            }

            var outer = Outer(child, child.Measure(available, double.PositiveInfinity));

            if (lineUsed > 0 && lineUsed + outer.Width > available)
            {
                widest = Math.Max(widest, lineUsed - _panel.ColumnSpacing);
                height += lineHeight + _panel.RowSpacing;
                lineUsed = 0;
                lineHeight = 0;
            }

            lineUsed += outer.Width + _panel.ColumnSpacing;
            lineHeight = Math.Max(lineHeight, outer.Height);
        }

        widest = Math.Max(widest, Math.Max(0, lineUsed - _panel.ColumnSpacing));

        return new Size(
            widest + padding.HorizontalThickness,
            height + lineHeight + padding.VerticalThickness);
    }

    public Size ArrangeChildren(Rect bounds)
    {
        var padding = _panel.Padding;
        var available = Math.Max(0, bounds.Width - padding.HorizontalThickness);

        var x = 0d;
        var y = 0d;
        var lineUsed = 0d;
        var lineHeight = 0d;

        foreach (var child in _panel.Children)
        {
            if (IsHidden(child))
            {
                continue;
            }

            // the measure pass already asked each child for its size; a child that has none yet
            // (a new item, mid-layout) is asked here rather than arranged at zero
            var size = child.DesiredSize;
            if (size.Width <= 0 || size.Height <= 0)
            {
                size = child.Measure(available, double.PositiveInfinity);
            }

            var margin = child.Margin;
            var outer = Outer(child, size);

            if (lineUsed > 0 && lineUsed + outer.Width > available)
            {
                y += lineHeight + _panel.RowSpacing;
                x = 0;
                lineUsed = 0;
                lineHeight = 0;
            }

            child.Arrange(new Rect(
                padding.Left + x + margin.Left,
                padding.Top + y + margin.Top,
                size.Width,
                size.Height));

            x += outer.Width + _panel.ColumnSpacing;
            lineUsed += outer.Width + _panel.ColumnSpacing;
            lineHeight = Math.Max(lineHeight, outer.Height);
        }

        return new Size(
            bounds.Width,
            padding.Top + y + lineHeight + padding.Bottom);
    }

    /// <summary>
    /// A hidden child takes no space — including the one the rows were broken around.
    /// <see cref="IView"/> itself has no IsVisible (CS1061); it lives on
    /// <see cref="VisualElement"/>, which every child of a layout is.
    /// </summary>
    private static bool IsHidden(IView child) =>
        child is VisualElement { IsVisible: false };

    private static Size Outer(IView child, Size size)
    {
        var margin = child.Margin;
        return new Size(size.Width + margin.HorizontalThickness, size.Height + margin.VerticalThickness);
    }
}
