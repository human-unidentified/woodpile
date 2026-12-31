using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

/// <summary>Two versions of a picture on top of each other, aligned at the top left corner.</summary>
internal sealed class ImageOverlay : Control
{
    public static readonly StyledProperty<ImageDiffMode> ModeProperty =
        AvaloniaProperty.Register<ImageOverlay, ImageDiffMode>(nameof(Mode));

    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<ImageOverlay, double>(nameof(Position));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<ImageOverlay, IBrush?>(nameof(LineBrush));

    private Bitmap? _before;
    private Bitmap? _after;

    static ImageOverlay() => AffectsRender<ImageOverlay>(ModeProperty, PositionProperty, LineBrushProperty);

    public ImageDiffMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>From 0 to 1: the place of the swipe line, or the opacity of the new version.</summary>
    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    // The view that owns the bitmaps disposes them.
    public void SetPictures(Bitmap before, Bitmap after)
    {
        _before = before;
        _after = after;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var natural = NaturalSize();
        return natural * Scale(natural, availableSize);
    }

    public override void Render(DrawingContext context)
    {
        if (_before is null || _after is null)
        {
            return;
        }

        var scale = Scale(NaturalSize(), Bounds.Size);
        var before = new Rect(_before.PixelSize.ToSize(1) * scale);
        var after = new Rect(_after.PixelSize.ToSize(1) * scale);
        var (width, height) = Bounds.Size;
        if (Mode == ImageDiffMode.OnionSkin)
        {
            context.DrawImage(_before, before);
            using (context.PushOpacity(Position))
            {
                context.DrawImage(_after, after);
            }

            return;
        }

        var line = width * Position;
        using (context.PushClip(new Rect(0, 0, line, height)))
        {
            context.DrawImage(_before, before);
        }

        using (context.PushClip(new Rect(line, 0, width - line, height)))
        {
            context.DrawImage(_after, after);
        }

        if (LineBrush is { } brush)
        {
            context.FillRectangle(brush, new Rect(Math.Clamp(line - 1, 0, Math.Max(0, width - 2)), 0, 2, height));
        }
    }

    private Size NaturalSize() => new(
        Math.Max(_before?.PixelSize.Width ?? 0, _after?.PixelSize.Width ?? 0),
        Math.Max(_before?.PixelSize.Height ?? 0, _after?.PixelSize.Height ?? 0));

    // A picture is never larger than its pixel size.
    private static double Scale(Size natural, Size available) => natural.Width <= 0 || natural.Height <= 0
        ? 1
        : Math.Min(1, Math.Min(available.Width / natural.Width, available.Height / natural.Height));
}
