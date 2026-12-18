using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Woodpile.Core.Model;

namespace Woodpile.App.Controls;

public sealed class DiffViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<DiffLine>?> LinesProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<DiffLine>?>(nameof(Lines));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<DiffViewControl, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<DiffViewControl, double>(nameof(DiffFontSize), 13.0);

    private readonly DiffCanvas _canvas;

    public DiffViewControl()
    {
        _canvas = new DiffCanvas();
        var scrollViewer = new ScrollViewer
        {
            Content = _canvas,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
        };

        _canvas.Attach(scrollViewer);
        Child = scrollViewer;
    }

    public IReadOnlyList<DiffLine>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public Typeface? DiffTypeface
    {
        get => GetValue(DiffTypefaceProperty);
        set => SetValue(DiffTypefaceProperty, value);
    }

    public double DiffFontSize
    {
        get => GetValue(DiffFontSizeProperty);
        set => SetValue(DiffFontSizeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LinesProperty)
        {
            _canvas.Lines = Lines ?? [];
        }
        else if (change.Property == DiffTypefaceProperty || change.Property == DiffFontSizeProperty)
        {
            _canvas.SetFont(DiffTypeface, DiffFontSize);
        }
    }

    private sealed class DiffCanvas : Control
    {
        private const int MaxCachedLineSets = 1024;

        private static readonly FontFamily DefaultMonoFamily = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono");

        private readonly Dictionary<int, CachedLineTexts> _textCache = new();
        private IReadOnlyList<DiffLine> _lines = [];
        private ScrollViewer? _scrollViewer;
        private bool? _cachedDarkTheme;
        private IBrush _foreground = Brushes.Black;
        private IBrush _muted = Brushes.Gray;
        private IBrush _addedBackground = Brushes.Transparent;
        private IBrush _removedBackground = Brushes.Transparent;
        private IBrush _hunkBackground = Brushes.Transparent;
        private Typeface _typeface = new(DefaultMonoFamily);
        private double _fontSize = 13.0;
        private double _rowHeight = 18.0;
        private double _gutterWidth = 48.0;
        private double _textLeft = 104.0;

        public DiffCanvas()
        {
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        }

        public IReadOnlyList<DiffLine> Lines
        {
            get => _lines;
            set
            {
                _lines = value;
                _textCache.Clear();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public void SetFont(Typeface? typeface, double fontSize)
        {
            var size = Math.Clamp(fontSize is > 0 and < 100 ? fontSize : 13.0, 6.0, 48.0);
            _typeface = typeface ?? new Typeface(DefaultMonoFamily);
            _fontSize = size;
            _rowHeight = Math.Max(10.0, Math.Ceiling(size * 1.55));
            _gutterWidth = Math.Max(30.0, Math.Round(size * (40.0 / 12.0)));
            _textLeft = (_gutterWidth * 2) + 8.0;
            _textCache.Clear();
            InvalidateMeasure();
            InvalidateVisual();
        }

        public void Attach(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
            scrollViewer.ScrollChanged += (_, _) => InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            return new Size(width, _lines.Count * _rowHeight);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            if (_lines.Count == 0)
            {
                return;
            }

            var dark = ActualThemeVariant == ThemeVariant.Dark;
            if (_cachedDarkTheme != dark)
            {
                _cachedDarkTheme = dark;
                _textCache.Clear();
                _foreground = FindBrush("WpTextBrush", Brushes.Black);
                _muted = FindBrush("WpMutedBrush", Brushes.Gray);
                _addedBackground = FindBrush("WpAddBgBrush", Brushes.Transparent);
                _removedBackground = FindBrush("WpDelBgBrush", Brushes.Transparent);
                _hunkBackground = FindBrush("WpHunkBrush", Brushes.Transparent);
            }

            var foreground = _foreground;
            var muted = _muted;
            var addedBackground = _addedBackground;
            var removedBackground = _removedBackground;
            var hunkBackground = _hunkBackground;

            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var viewportHeight = _scrollViewer?.Viewport.Height ?? Bounds.Height;
            if (viewportHeight <= 0)
            {
                viewportHeight = Bounds.Height;
            }

            var first = Math.Max(0, (int)Math.Floor(offsetY / _rowHeight));
            var last = Math.Min(_lines.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / _rowHeight));
            var width = Bounds.Width;

            for (var i = first; i <= last; i++)
            {
                var line = _lines[i];
                var y = i * _rowHeight;

                if (line.Kind == DiffLineKind.Added)
                {
                    context.DrawRectangle(addedBackground, null, new Rect(0, y, width, _rowHeight));
                }
                else if (line.Kind == DiffLineKind.Removed)
                {
                    context.DrawRectangle(removedBackground, null, new Rect(0, y, width, _rowHeight));
                }
                else if (line.Kind == DiffLineKind.HunkHeader)
                {
                    context.DrawRectangle(hunkBackground, null, new Rect(0, y, width, _rowHeight));
                }

                if (!_textCache.TryGetValue(i, out var texts))
                {
                    if (_textCache.Count >= MaxCachedLineSets)
                    {
                        _textCache.Clear();
                    }

                    var bodyBrush = line.Kind == DiffLineKind.HunkHeader ? muted : foreground;
                    texts = new CachedLineTexts(
                        line.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        line.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        CreateText(line.Text, bodyBrush));
                    _textCache.Add(i, texts);
                }

                var textY = y + ((_rowHeight - texts.Body.Height) / 2);

                if (texts.OldLine is not null)
                {
                    context.DrawText(texts.OldLine, new Point(_gutterWidth - 6 - texts.OldLine.Width, textY));
                }

                if (texts.NewLine is not null)
                {
                    context.DrawText(texts.NewLine, new Point((_gutterWidth * 2) - 6 - texts.NewLine.Width, textY));
                }

                using (context.PushClip(new Rect(_textLeft, y, Math.Max(0, width - _textLeft), _rowHeight)))
                {
                    context.DrawText(texts.Body, new Point(_textLeft, textY));
                }
            }
        }

        private FormattedText CreateText(string text, IBrush foreground)
        {
            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _typeface,
                _fontSize,
                foreground);
        }

        private IBrush FindBrush(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
                ? brush
                : fallback;

        private readonly record struct CachedLineTexts(FormattedText? OldLine, FormattedText? NewLine, FormattedText Body);
    }
}
