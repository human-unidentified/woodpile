using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

/// <summary>
/// The old and the new version of images. It decodes off the UI thread and owns the bitmaps.
/// </summary>
internal sealed class ImageDiffView : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<ImageComparison>?> ImagesProperty =
        AvaloniaProperty.Register<ImageDiffView, IReadOnlyList<ImageComparison>?>(nameof(Images));

    public static readonly StyledProperty<ImageDiffMode> ImageModeProperty =
        AvaloniaProperty.Register<ImageDiffView, ImageDiffMode>(nameof(ImageMode), defaultBindingMode: BindingMode.TwoWay);

    private const long MaxPixels = 40_000_000;
    private const long MaxSmallPixels = 4_000_000;
    private const double MinListImageHeight = 64;
    private const double MaxListImageHeight = 200;

    // A picture that is shown alone keeps at least this height with its labels and controls. Below it the view scrolls.
    private const double MinTwoVersionsHeight = 280;
    private const double MinOneVersionHeight = 160;

    // The title, the labels and the padding around one picture of the list.
    private const double ListTextHeight = 96;

    private readonly List<Bitmap> _bitmaps = [];
    private ImageCompareModes? _modes;
    private int _generation;
    private Typeface _headerTypeface;
    private double _headerFontSize;

    public IReadOnlyList<ImageComparison>? Images
    {
        get => GetValue(ImagesProperty);
        set => SetValue(ImagesProperty, value);
    }

    /// <summary>The font of the name bar above each picture of a list, the same as in the diff text.</summary>
    public void SetHeaderFont(Typeface typeface, double fontSize)
    {
        _headerTypeface = typeface;
        _headerFontSize = fontSize;
        if (Child is ScrollViewer { Content: StackPanel list })
        {
            foreach (var header in list.Children.OfType<StackPanel>().SelectMany(entry => entry.Children.OfType<DiffFileHeaderBar>()))
            {
                header.SetFont(typeface, fontSize);
            }

            InvalidateMeasure();
        }
    }

    public ImageDiffMode ImageMode
    {
        get => GetValue(ImageModeProperty);
        set => SetValue(ImageModeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ImagesProperty)
        {
            Rebuild();
        }
        else if (change.Property == ImageModeProperty)
        {
            _modes?.Show(ImageMode);
        }
    }

    // One picture of the list fits in the view, also when the view is low.
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is ScrollViewer { Content: Grid single })
        {
            var min = single.ColumnDefinitions.Count == 1 ? MinOneVersionHeight : MinTwoVersionsHeight;
            single.MaxHeight = Math.Max(availableSize.Height, min) - single.Margin.Top - single.Margin.Bottom;
        }
        else if (Child is ScrollViewer { Content: StackPanel list })
        {
            var text = ListTextHeight + DiffFileHeader.Height(_headerFontSize);
            var height = new GridLength(
                Math.Clamp(availableSize.Height - text, MinListImageHeight, MaxListImageHeight));
            foreach (var grid in list.Children.OfType<StackPanel>().SelectMany(entry => entry.Children.OfType<Grid>()))
            {
                grid.RowDefinitions[2].Height = height;
            }
        }

        return base.MeasureOverride(availableSize);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Release();
    }

    private void Release()
    {
        _generation++;
        _modes = null;
        Child = null;
        foreach (var bitmap in _bitmaps)
        {
            bitmap.Dispose();
        }

        _bitmaps.Clear();
    }

    private void Rebuild()
    {
        Release();
        if (Images is not { Count: > 0 } images || TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        if (images[0].Title is null)
        {
            Child = new ScrollViewer { Content = Build(images[0]) };
            return;
        }

        var list = new StackPanel();
        list.Classes.Add("imageList");
        list.Children.AddRange(images.Select(BuildListed));
        Child = new ScrollViewer { Content = list };
    }

    private Control BuildListed(ImageComparison comparison)
    {
        var entry = new StackPanel();
        entry.Children.Add(new DiffFileHeaderBar(comparison.Title!, _headerTypeface, _headerFontSize));
        entry.Children.Add(Build(comparison));
        return entry;
    }

    private Control Build(ImageComparison comparison)
    {
        var isListed = comparison.Title is not null;
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            ColumnDefinitions = new ColumnDefinitions(comparison.IsSingleVersion ? "*" : "*,*"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        grid.Classes.Add("imageDiff");
        var summary = Text(Summary(comparison), "caption");
        summary.IsVisible = summary.Text!.Length > 0;
        Grid.SetColumnSpan(summary, grid.ColumnDefinitions.Count);
        grid.Children.Add(summary);

        if (comparison.IsSingleVersion)
        {
            AddSide(grid, 0, comparison.After!, null, null, MaxPixels);
            return grid;
        }

        var maxPixels = isListed ? MaxSmallPixels : MaxPixels;
        var isChange = comparison is { Before: not null, After: not null };
        var oldPicture = comparison.Before is { } before
            ? AddSide(grid, 0, before, isChange ? "Before" : "Deleted", "removed", maxPixels)
            : null;
        var newPicture = comparison.After is { } after
            ? AddSide(grid, 1, after, isChange ? "After" : "Added", "added", maxPixels)
            : null;
        if (!isListed && oldPicture is not null && newPicture is not null)
        {
            _modes = new ImageCompareModes(grid, oldPicture, newPicture, ChooseMode);
        }

        return grid;
    }

    private void ChooseMode(ImageDiffMode mode)
    {
        SetCurrentValue(ImageModeProperty, mode);

        // A click on the checked button unchecks it, and the mode does not change.
        _modes?.Show(ImageMode);
    }

    private static string Summary(ImageComparison comparison)
    {
        if (comparison is not { IsSingleVersion: false, Before: { } before, After: { } after })
        {
            return string.Empty;
        }

        var bytes = after.Size - before.Size;
        return bytes == 0
            ? "Same file size"
            : $"File size {(bytes > 0 ? "+" : "-")}{RepoTreeRow.FormatSize(Math.Abs(bytes))}";
    }

    private static TextBlock Text(string text, string classes)
    {
        var block = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        block.Classes.AddRange(classes.Split(' '));
        return block;
    }

    private Image AddSide(Grid grid, int column, ImageSide side, string? label, string? role, long maxPixels)
    {
        var picture = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapInterpolationMode(picture, BitmapInterpolationMode.HighQuality);
        AutomationProperties.SetName(picture, label ?? "Image");
        var frame = new Border
        {
            Child = picture,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        frame.Classes.Add("imageFrame");
        if (role is not null)
        {
            frame.Classes.Add(role);
            var caption = Text(label!, "caption");
            Grid.SetRow(caption, 1);
            Grid.SetColumn(caption, column);
            grid.Children.Add(caption);
        }

        var problem = Text(string.Empty, "body muted");
        problem.TextWrapping = TextWrapping.Wrap;
        problem.TextAlignment = TextAlignment.Center;
        problem.VerticalAlignment = VerticalAlignment.Center;
        problem.IsVisible = false;
        var details = Text(RepoTreeRow.FormatSize(side.Size), "caption muted");
        details.TextWrapping = TextWrapping.Wrap;
        details.TextAlignment = TextAlignment.Center;
        foreach (var (control, row) in new (Control, int)[] { (frame, 2), (problem, 2), (details, 3) })
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }

        if (side.Content is { } content)
        {
            _ = DecodeAsync(content, side.Size, maxPixels, picture, problem, details, _generation);
        }
        else
        {
            problem.Text = ImageDecoder.TooLargeMessage;
            problem.IsVisible = true;
        }

        return picture;
    }

    private async Task DecodeAsync(
        byte[] content,
        long size,
        long maxPixels,
        Image picture,
        TextBlock problem,
        TextBlock details,
        int generation)
    {
        var decoded = await Task.Run(() => ImageDecoder.Decode(content, maxPixels));

        // Another diff is on screen now.
        if (generation != _generation)
        {
            decoded.Bitmap?.Dispose();
            return;
        }

        if (decoded.Width > 0)
        {
            details.Text = string.Create(
                CultureInfo.InvariantCulture,
                $"{decoded.Width} × {decoded.Height} px · {RepoTreeRow.FormatSize(size)}");
        }

        if (decoded.Bitmap is { } bitmap)
        {
            _bitmaps.Add(bitmap);
            picture.Source = bitmap;
            ((Border)picture.Parent!).IsVisible = true;
            _modes?.Show(ImageMode);
        }
        else
        {
            problem.Text = decoded.Problem;
            problem.IsVisible = true;
        }
    }
}
