using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Controls;

/// <summary>The file header bar as a control, for the pictures, which are not rows of the diff canvas.</summary>
internal sealed class DiffFileHeaderBar : Control
{
    private readonly string _path;
    private Typeface _typeface;
    private double _fontSize;

    public DiffFileHeaderBar(string path, Typeface typeface, double fontSize)
    {
        _path = path;
        _typeface = typeface;
        _fontSize = fontSize;
        ToolTip.SetTip(this, path);
        AutomationProperties.SetName(this, path);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public void SetFont(Typeface typeface, double fontSize)
    {
        _typeface = typeface;
        _fontSize = fontSize;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, DiffFileHeader.Height(_fontSize));

    public override void Render(DrawingContext context)
    {
        var (name, _) = DiffFileHeader.Fit(
            _path,
            Math.Max(0, Bounds.Width - (DiffFileHeader.Inset * 2)),
            _typeface,
            _fontSize,
            Brush("WpTextBrush"));
        DiffFileHeader.Draw(context, new Rect(Bounds.Size), name, Brush("WpPaneBrush"), Brush("WpBorderBrush"));
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : Brushes.Transparent;
}
