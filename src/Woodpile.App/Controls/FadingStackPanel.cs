using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Controls;

public sealed class FadingStackPanel : StackPanel
{
    private const double FitTolerance = 0.5;
    private const string FadeMaskKey = "WpFadeRightMask";

    private IBrush? _fadeMask;

    public FadingStackPanel()
    {
        // The opacity mask uses rendered subtree bounds, so a transparent
        // background keeps the fade at the full cell edge instead of the content end.
        Background = Brushes.Transparent;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        var contentWidth = 0.0;
        var visibleCount = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }

            contentWidth += child.DesiredSize.Width;
            visibleCount++;
        }

        if (visibleCount > 1)
        {
            contentWidth += Spacing * (visibleCount - 1);
        }

        var mask = contentWidth <= finalSize.Width + FitTolerance ? null : ResolveFadeMask();
        if (!ReferenceEquals(OpacityMask, mask))
        {
            OpacityMask = mask;
        }

        return size;
    }

    private IBrush? ResolveFadeMask()
    {
        if (_fadeMask is not null)
        {
            return _fadeMask;
        }

        if (Application.Current is { } app
            && app.TryFindResource(FadeMaskKey, app.ActualThemeVariant, out var value)
            && value is IBrush brush)
        {
            _fadeMask = brush;
            return brush;
        }

        return null;
    }
}
