using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Controls;

/// <summary>A one-line row that never scales its children down.</summary>
public sealed class SingleRowPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<SingleRowPanel, double>(nameof(Spacing));

    public static readonly StyledProperty<bool> ShrinkToFitProperty =
        AvaloniaProperty.Register<SingleRowPanel, bool>(nameof(ShrinkToFit));

    static SingleRowPanel()
    {
        AffectsMeasure<SingleRowPanel>(SpacingProperty, ShrinkToFitProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Makes children narrower when they do not fit. Otherwise the last ones are hidden.</summary>
    public bool ShrinkToFit
    {
        get => GetValue(ShrinkToFitProperty);
        set => SetValue(ShrinkToFitProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = 0.0;
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        var gaps = Spacing * Math.Max(0, Children.Count - 1);
        if (ShrinkToFit && width + gaps > availableSize.Width && width > 0)
        {
            var scale = Math.Max(0, availableSize.Width - gaps) / width;
            foreach (var child in Children)
            {
                child.Measure(new Size(child.DesiredSize.Width * scale, availableSize.Height));
            }
        }

        return new Size(Math.Min(width + gaps, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        var hidden = false;
        foreach (var child in Children)
        {
            var width = child.DesiredSize.Width;
            if (!ShrinkToFit)
            {
                hidden = hidden || x + width > finalSize.Width + 0.5;

                // A hidden button must not take Tab focus.
                child.IsEnabled = !hidden;
            }

            child.Arrange(new Rect(hidden ? finalSize.Width + Spacing : x, 0, width, finalSize.Height));
            x += width + Spacing;
        }

        return finalSize;
    }
}
