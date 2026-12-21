using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

/// <summary>
/// Draws a thin vertical line over a <see cref="TextBox"/> after <see cref="Column"/> characters.
/// Put it in the same grid cell as the text box. It needs a monospace font to be exact.
/// </summary>
public sealed class ColumnGuideLine : Control
{
    public static readonly StyledProperty<TextBox?> TargetProperty =
        AvaloniaProperty.Register<ColumnGuideLine, TextBox?>(nameof(Target));

    public static readonly StyledProperty<int> ColumnProperty =
        AvaloniaProperty.Register<ColumnGuideLine, int>(nameof(Column), 72);

    public static readonly StyledProperty<IBrush?> BrushProperty =
        AvaloniaProperty.Register<ColumnGuideLine, IBrush?>(nameof(Brush));

    private TextBox? _target;
    private ScrollViewer? _scroll;

    static ColumnGuideLine()
    {
        AffectsRender<ColumnGuideLine>(ColumnProperty, BrushProperty, TargetProperty);
    }

    public ColumnGuideLine()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TextBox? Target
    {
        get => GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public int Column
    {
        get => GetValue(ColumnProperty);
        set => SetValue(ColumnProperty, value);
    }

    public IBrush? Brush
    {
        get => GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TargetProperty)
        {
            AttachTarget(Target);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AttachTarget(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachTarget(Target);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var target = _target;
        var brush = Brush;
        if (target is null || brush is null || Column <= 0)
        {
            return;
        }

        var typeface = FontSafety.EnsureTypeface(
            new Typeface(target.FontFamily, target.FontStyle, target.FontWeight, target.FontStretch),
            FontSafety.DefaultDiffFamily);
        const int sample = 10;
        var width = new FormattedText(
            new string('0', sample),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            target.FontSize,
            Avalonia.Media.Brushes.Black).WidthIncludingTrailingWhitespace / sample;

        var scrollX = _scroll?.Offset.X ?? 0;
        var left = target.Padding.Left + target.BorderThickness.Left;
        var x = Math.Round(left + (Column * width) - scrollX) + 0.5;
        var textRight = Bounds.Width - target.Padding.Right - target.BorderThickness.Right;
        if (x < left || x > textRight)
        {
            return;
        }

        var top = target.BorderThickness.Top;
        context.DrawLine(new Pen(brush, 1), new Point(x, top), new Point(x, Bounds.Height - target.BorderThickness.Bottom));
    }

    private void AttachTarget(TextBox? target)
    {
        if (ReferenceEquals(_target, target))
        {
            return;
        }

        if (_target is not null)
        {
            _target.PropertyChanged -= OnTargetPropertyChanged;
            _target.TemplateApplied -= OnTargetTemplateApplied;
        }

        AttachScroll(null);
        _target = target;
        if (target is not null)
        {
            target.PropertyChanged += OnTargetPropertyChanged;
            target.TemplateApplied += OnTargetTemplateApplied;
            AttachScroll(target.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault());
        }

        InvalidateVisual();
    }

    private void OnTargetPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TemplatedControl.FontFamilyProperty
            || e.Property == TemplatedControl.FontSizeProperty
            || e.Property == TemplatedControl.FontWeightProperty
            || e.Property == TemplatedControl.FontStyleProperty
            || e.Property == TemplatedControl.PaddingProperty
            || e.Property == TemplatedControl.BorderThicknessProperty)
        {
            InvalidateVisual();
        }
    }

    private void OnTargetTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        AttachScroll(e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"));
        InvalidateVisual();
    }

    private void AttachScroll(ScrollViewer? scroll)
    {
        if (ReferenceEquals(_scroll, scroll))
        {
            return;
        }

        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
        }

        _scroll = scroll;
        if (scroll is not null)
        {
            scroll.ScrollChanged += OnScrollChanged;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();
}
