using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

public sealed class DiffViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<DiffSampleLine>?> LinesProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<DiffSampleLine>?>(nameof(Lines));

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

    public IReadOnlyList<DiffSampleLine>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LinesProperty)
        {
            _canvas.Lines = Lines ?? [];
        }
    }

    private sealed class DiffCanvas : Control
    {
        private const double RowHeight = 18.0;
        private const double GutterWidth = 48.0;
        private const double TextLeft = (GutterWidth * 2) + 8.0;
        private const int MaxCachedLineSets = 1024;

        private static readonly Typeface MonoTypeface = new(new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"));
        private static readonly IBrush LightForeground = new SolidColorBrush(Color.Parse("#1F2937"));
        private static readonly IBrush DarkForeground = new SolidColorBrush(Color.Parse("#E5E7EB"));
        private static readonly IBrush LightMuted = new SolidColorBrush(Color.Parse("#6B7280"));
        private static readonly IBrush DarkMuted = new SolidColorBrush(Color.Parse("#9CA3AF"));
        private static readonly IBrush LightAddedBackground = new SolidColorBrush(Color.Parse("#E8F8EC"));
        private static readonly IBrush DarkAddedBackground = new SolidColorBrush(Color.Parse("#163B23"));
        private static readonly IBrush LightRemovedBackground = new SolidColorBrush(Color.Parse("#FDEBEC"));
        private static readonly IBrush DarkRemovedBackground = new SolidColorBrush(Color.Parse("#4A1D22"));

        private readonly Dictionary<int, CachedLineTexts> _textCache = new();
        private IReadOnlyList<DiffSampleLine> _lines = [];
        private ScrollViewer? _scrollViewer;
        private bool? _cachedDarkTheme;

        public IReadOnlyList<DiffSampleLine> Lines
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

        public void Attach(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
            scrollViewer.ScrollChanged += (_, _) => InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            return new Size(width, _lines.Count * RowHeight);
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
            }

            var foreground = dark ? DarkForeground : LightForeground;
            var muted = dark ? DarkMuted : LightMuted;
            var addedBackground = dark ? DarkAddedBackground : LightAddedBackground;
            var removedBackground = dark ? DarkRemovedBackground : LightRemovedBackground;

            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var viewportHeight = _scrollViewer?.Viewport.Height ?? Bounds.Height;
            if (viewportHeight <= 0)
            {
                viewportHeight = Bounds.Height;
            }

            var first = Math.Max(0, (int)Math.Floor(offsetY / RowHeight));
            var last = Math.Min(_lines.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / RowHeight));
            var width = Bounds.Width;

            for (var i = first; i <= last; i++)
            {
                var line = _lines[i];
                var y = i * RowHeight;

                if (line.Kind == DiffLineKind.Added)
                {
                    context.DrawRectangle(addedBackground, null, new Rect(0, y, width, RowHeight));
                }
                else if (line.Kind == DiffLineKind.Removed)
                {
                    context.DrawRectangle(removedBackground, null, new Rect(0, y, width, RowHeight));
                }

                if (!_textCache.TryGetValue(i, out var texts))
                {
                    if (_textCache.Count >= MaxCachedLineSets)
                    {
                        _textCache.Clear();
                    }

                    texts = new CachedLineTexts(
                        line.OldLine is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        line.NewLine is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        CreateText(line.Text, foreground));
                    _textCache.Add(i, texts);
                }

                var textY = y + ((RowHeight - texts.Body.Height) / 2);

                if (texts.OldLine is not null)
                {
                    context.DrawText(texts.OldLine, new Point(GutterWidth - 6 - texts.OldLine.Width, textY));
                }

                if (texts.NewLine is not null)
                {
                    context.DrawText(texts.NewLine, new Point((GutterWidth * 2) - 6 - texts.NewLine.Width, textY));
                }

                using (context.PushClip(new Rect(TextLeft, y, Math.Max(0, width - TextLeft), RowHeight)))
                {
                    context.DrawText(texts.Body, new Point(TextLeft, textY));
                }
            }
        }

        private static FormattedText CreateText(string text, IBrush foreground)
        {
            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                MonoTypeface,
                13.0,
                foreground);
        }

        private readonly record struct CachedLineTexts(FormattedText? OldLine, FormattedText? NewLine, FormattedText Body);
    }
}
