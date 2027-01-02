using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Woodpile.App.Controls;

/// <summary>A switch and the text after it. The switch takes short labels when the full ones do not fit.</summary>
public sealed class ShortLabelRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ShortLabelRow, double>(nameof(Spacing));

    static ShortLabelRow() => AffectsMeasure<ShortLabelRow>(SpacingProperty);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (first, rest) = (Children[0], Children[1]);
        var unlimited = availableSize.WithWidth(double.PositiveInfinity);
        Measure(first, unlimited, shorten: false);
        if (first.DesiredSize.Width > availableSize.Width)
        {
            Measure(first, unlimited, shorten: true);
            Trim(first, unlimited, first.DesiredSize.Width - availableSize.Width);
        }

        var taken = first.DesiredSize.Width + Spacing;
        rest.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - taken)));
        return new Size(
            taken + rest.DesiredSize.Width,
            Math.Max(first.DesiredSize.Height, rest.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (first, rest) = (Children[0], Children[1]);
        var width = first.DesiredSize.Width;
        first.Arrange(new Rect(0, 0, width, finalSize.Height));
        var start = width + Spacing;
        rest.Arrange(new Rect(start, 0, Math.Max(0, finalSize.Width - start), finalSize.Height));
        return finalSize;
    }

    private void Measure(Control control, Size size, bool shorten)
    {
        foreach (var label in control.GetLogicalDescendants().OfType<ShortLabel>())
        {
            label.Text = shorten ? label.ShortText : label.FullText;
            label.MaxWidth = double.PositiveInfinity;
            InvalidateUpTo(label);
        }

        control.Measure(size);
    }

    private void Trim(Control control, Size size, double excess)
    {
        if (excess <= 0)
        {
            return;
        }

        foreach (var label in control.GetLogicalDescendants().OfType<ShortLabel>().OrderByDescending(label => label.DesiredSize.Width).ToList())
        {
            var width = label.DesiredSize.Width - label.Margin.Left - label.Margin.Right;
            var trimmed = Math.Max(16, width - excess);
            if (excess <= 0 || trimmed >= width)
            {
                continue;
            }

            label.MaxWidth = trimmed;
            excess -= width - trimmed;
            InvalidateUpTo(label);
        }

        control.Measure(size);
    }

    // A control between the label and this panel would answer with its old size.
    private void InvalidateUpTo(Control label)
    {
        foreach (var parent in label.GetVisualAncestors().OfType<Control>().TakeWhile(parent => parent != this))
        {
            parent.InvalidateMeasure();
        }
    }
}
