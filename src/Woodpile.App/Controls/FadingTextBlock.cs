using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

public sealed class FadingTextBlock : TextBlock
{
    private const double FitTolerance = 0.5;
    private const string FadeMaskKey = "WpFadeRightMask";

    private string? _cachedText;
    private FontFamily? _cachedFontFamily;
    private double _cachedFontSize;
    private FontStyle _cachedFontStyle;
    private FontWeight _cachedFontWeight;
    private FontStretch _cachedFontStretch;
    private FlowDirection _cachedFlowDirection;
    private double _cachedTextWidth;
    private bool _hasCachedWidth;
    private IBrush? _fadeMask;

    public FadingTextBlock()
    {
        // The opacity mask uses rendered subtree bounds, so a transparent
        // background keeps the fade at the full cell edge instead of the text end.
        Background = Brushes.Transparent;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        var text = Text;
        var available = Math.Max(0, finalSize.Width - Padding.Left - Padding.Right);
        var fits = string.IsNullOrEmpty(text) || MeasureTextWidth(text) <= available + FitTolerance;
        var mask = fits ? null : ResolveFadeMask();
        if (!ReferenceEquals(OpacityMask, mask))
        {
            OpacityMask = mask;
        }

        return size;
    }

    private double MeasureTextWidth(string text)
    {
        if (_hasCachedWidth
            && string.Equals(_cachedText, text, StringComparison.Ordinal)
            && Equals(_cachedFontFamily, FontFamily)
            && _cachedFontSize == FontSize
            && _cachedFontStyle == FontStyle
            && _cachedFontWeight == FontWeight
            && _cachedFontStretch == FontStretch
            && _cachedFlowDirection == FlowDirection)
        {
            return _cachedTextWidth;
        }

        var typeface = FontSafety.EnsureTypeface(
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretch),
            FontFamily.Default);
        _cachedTextWidth = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection,
            typeface,
            FontSize,
            Brushes.Black).Width;
        _cachedText = text;
        _cachedFontFamily = FontFamily;
        _cachedFontSize = FontSize;
        _cachedFontStyle = FontStyle;
        _cachedFontWeight = FontWeight;
        _cachedFontStretch = FontStretch;
        _cachedFlowDirection = FlowDirection;
        _hasCachedWidth = true;
        return _cachedTextWidth;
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
