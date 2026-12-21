using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.Controls;

public sealed class DiffViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<DiffLine>?> LinesProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<DiffLine>?>(nameof(Lines));

    public static readonly StyledProperty<DiffViewMode> ModeProperty =
        AvaloniaProperty.Register<DiffViewControl, DiffViewMode>(nameof(Mode), DiffViewMode.Inline);

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<DiffViewControl, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<DiffViewControl, double>(nameof(DiffFontSize), 13.0);

    public static readonly StyledProperty<IReadOnlyList<HunkItem>?> HunksProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<HunkItem>?>(nameof(Hunks));

    public static readonly StyledProperty<bool> ShowHunkButtonsProperty =
        AvaloniaProperty.Register<DiffViewControl, bool>(nameof(ShowHunkButtons));

    private readonly DiffCanvas _canvas;

    public DiffViewControl()
    {
        _canvas = new DiffCanvas();
        _canvas.StageHunkRequested += (_, hunk) => StageHunkRequested?.Invoke(this, hunk);
        _canvas.DiscardHunkRequested += (_, hunk) => DiscardHunkRequested?.Invoke(this, hunk);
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

    public DiffViewMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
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

    public IReadOnlyList<HunkItem>? Hunks
    {
        get => GetValue(HunksProperty);
        set => SetValue(HunksProperty, value);
    }

    public bool ShowHunkButtons
    {
        get => GetValue(ShowHunkButtonsProperty);
        set => SetValue(ShowHunkButtonsProperty, value);
    }

    public event EventHandler<HunkItem>? StageHunkRequested;

    public event EventHandler<HunkItem>? DiscardHunkRequested;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LinesProperty)
        {
            _canvas.Lines = Lines ?? [];
        }
        else if (change.Property == HunksProperty)
        {
            _canvas.Hunks = Hunks ?? [];
        }
        else if (change.Property == ShowHunkButtonsProperty)
        {
            _canvas.ShowHunkButtons = ShowHunkButtons;
        }
        else if (change.Property == ModeProperty)
        {
            _canvas.Mode = Mode;
        }
        else if (change.Property == DiffTypefaceProperty || change.Property == DiffFontSizeProperty)
        {
            _canvas.SetFont(DiffTypeface, DiffFontSize);
        }
    }

    private sealed class DiffCanvas : Control
    {
        private const int MaxCachedLineSets = 1024;

        private readonly Dictionary<int, CachedLineTexts> _textCache = new();
        private readonly Dictionary<int, CachedSideBySideTexts> _sideCache = new();
        private readonly List<HunkHitTarget> _hunkHitTargets = [];
        private IReadOnlyList<DiffLine> _lines = [];
        private IReadOnlyList<SideBySideRow> _rows = [];
        private IReadOnlyList<HunkItem> _hunks = [];
        private bool _showHunkButtons;
        private DiffViewMode _mode = DiffViewMode.Inline;
        private ScrollViewer? _scrollViewer;
        private bool? _cachedDarkTheme;
        private IBrush _foreground = Brushes.Black;
        private IBrush _muted = Brushes.Gray;
        private IBrush _addedBackground = Brushes.Transparent;
        private IBrush _removedBackground = Brushes.Transparent;
        private IBrush _hunkBackground = Brushes.Transparent;
        private IBrush _paneBackground = Brushes.Transparent;
        private IBrush _borderBrush = Brushes.Gray;
        private IBrush _buttonBackground = Brushes.Transparent;
        private IBrush _addedMarker = Brushes.Green;
        private IBrush _removedMarker = Brushes.Red;
        private Typeface _typeface = new(FontSafety.DefaultDiffFamily);
        private Typeface _boldTypeface = new(FontSafety.DefaultDiffFamily, FontStyle.Normal, FontWeight.SemiBold);
        private double _fontSize = 13.0;
        private double _rowHeight = 18.0;
        private double _textHeight = 18.0;
        private double _gutterWidth = 48.0;
        private double _markerWidth = 8.0;
        private double _textLeft = 104.0;

        public DiffCanvas()
        {
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
            PointerPressed += OnPointerPressed;
        }

        public event EventHandler<HunkItem>? StageHunkRequested;

        public event EventHandler<HunkItem>? DiscardHunkRequested;

        public IReadOnlyList<HunkItem> Hunks
        {
            get => _hunks;
            set
            {
                _hunks = value;
                InvalidateVisual();
            }
        }

        public bool ShowHunkButtons
        {
            get => _showHunkButtons;
            set
            {
                if (_showHunkButtons == value)
                {
                    return;
                }

                _showHunkButtons = value;
                InvalidateVisual();
            }
        }

        public IReadOnlyList<DiffLine> Lines
        {
            get => _lines;
            set
            {
                _lines = value;
                _rows = SideBySideBuilder.Build(value);
                _textCache.Clear();
                _sideCache.Clear();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public DiffViewMode Mode
        {
            get => _mode;
            set
            {
                if (_mode == value)
                {
                    return;
                }

                _mode = value;
                _textCache.Clear();
                _sideCache.Clear();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public void SetFont(Typeface? typeface, double fontSize)
        {
            var size = Math.Clamp(fontSize is > 0 and < 100 ? fontSize : 13.0, 6.0, 48.0);
            _typeface = FontSafety.EnsureTypeface(typeface, FontSafety.DefaultDiffFamily);
            _boldTypeface = FontSafety.EnsureTypeface(
                new Typeface(_typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold),
                FontSafety.DefaultDiffFamily);
            _fontSize = size;
            _rowHeight = Math.Max(10.0, Math.Ceiling(size * 1.55));
            _textHeight = new FormattedText(
                "Ag",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _typeface,
                _fontSize,
                Brushes.Black).Height;
            _gutterWidth = Math.Max(30.0, Math.Round(size * (40.0 / 12.0)));
            _markerWidth = Math.Ceiling(new FormattedText(
                "+",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _boldTypeface,
                _fontSize,
                Brushes.Black).Width);
            _textLeft = (_gutterWidth * 2) + _markerWidth + 8.0;
            _textCache.Clear();
            _sideCache.Clear();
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
            var count = _mode == DiffViewMode.SideBySide ? _rows.Count : _lines.Count;
            return new Size(width, count * _rowHeight);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            if (_mode == DiffViewMode.SideBySide)
            {
                RenderSideBySide(context);
                return;
            }

            RenderInline(context);
        }

        private void RenderInline(DrawingContext context)
        {
            _hunkHitTargets.Clear();
            if (_lines.Count == 0)
            {
                return;
            }

            EnsureThemeBrushes();
            var foreground = _foreground;
            var muted = _muted;
            var addedBackground = _addedBackground;
            var removedBackground = _removedBackground;
            var hunkBackground = _hunkBackground;
            var buttonBackground = _buttonBackground;
            var borderBrush = _borderBrush;
            var buttonPen = new Pen(borderBrush, 1);

            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var viewportHeight = ViewportHeight();
            var first = Math.Max(0, (int)Math.Floor(offsetY / _rowHeight));
            var last = Math.Min(_lines.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / _rowHeight));
            var width = Bounds.Width;
            var hunkIndex = 0;
            for (var i = 0; i < first; i++)
            {
                if (_lines[i].Kind == DiffLineKind.HunkHeader)
                {
                    hunkIndex++;
                }
            }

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
                else if (line.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader)
                {
                    context.DrawRectangle(hunkBackground, null, new Rect(0, y, width, _rowHeight));
                }

                if (!_textCache.TryGetValue(i, out var texts))
                {
                    if (_textCache.Count >= MaxCachedLineSets)
                    {
                        _textCache.Clear();
                    }

                    var bodyBrush = line.Kind is DiffLineKind.HunkHeader or DiffLineKind.Message ? muted : foreground;
                    var bold = line.Kind == DiffLineKind.FileHeader;
                    texts = new CachedLineTexts(
                        line.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        line.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        CreateText(line.Text, bodyBrush, bold),
                        CreateMarker(line.Kind));
                    _textCache.Add(i, texts);
                }

                var textY = y + ((_rowHeight - _textHeight) / 2);
                var headerTextRight = width;

                if (line.Kind == DiffLineKind.Message)
                {
                    var messageX = Math.Max(0, (width - texts.Body.Width) / 2);
                    context.DrawText(texts.Body, new Point(messageX, textY));
                    continue;
                }

                if (line.Kind == DiffLineKind.HunkHeader)
                {
                    var hunk = hunkIndex < _hunks.Count ? _hunks[hunkIndex] : null;
                    hunkIndex++;
                    if (_showHunkButtons && hunk is not null)
                    {
                        var buttonY = y + 1;
                        var buttonHeight = Math.Max(0, _rowHeight - 2);
                        var discardLabel = CreateText("Discard hunk", foreground);
                        var stageLabel = CreateText(hunk.Label, foreground);
                        var discardRect = PlaceHunkButton(context, buttonPen, buttonBackground, discardLabel, width - 8, buttonY, buttonHeight);
                        var stageRect = PlaceHunkButton(context, buttonPen, buttonBackground, stageLabel, discardRect.X - 6, buttonY, buttonHeight);
                        headerTextRight = stageRect.X - 8;
                        _hunkHitTargets.Add(new HunkHitTarget(stageRect, hunk, IsDiscard: false));
                        _hunkHitTargets.Add(new HunkHitTarget(discardRect, hunk, IsDiscard: true));
                    }
                }

                if (texts.OldLine is not null)
                {
                    context.DrawText(texts.OldLine, new Point(_gutterWidth - 6 - texts.OldLine.Width, textY));
                }

                if (texts.NewLine is not null)
                {
                    context.DrawText(texts.NewLine, new Point((_gutterWidth * 2) - 6 - texts.NewLine.Width, textY));
                }

                if (texts.Marker is not null)
                {
                    context.DrawText(texts.Marker, new Point((_gutterWidth * 2) + 4, textY));
                }

                var textWidth = Math.Max(0, headerTextRight - _textLeft);
                using (context.PushClip(new Rect(_textLeft, y, textWidth, _rowHeight)))
                {
                    context.DrawText(texts.Body, new Point(_textLeft, textY));
                }
            }
        }

        private static Rect PlaceHunkButton(
            DrawingContext context,
            IPen pen,
            IBrush background,
            FormattedText label,
            double right,
            double y,
            double height)
        {
            var width = Math.Ceiling(label.Width) + 10;
            var rect = new Rect(Math.Max(0, right - width), y, width, height);
            context.DrawRectangle(background, pen, rect, 3, 3);
            var textY = y + ((height - label.Height) / 2);
            context.DrawText(label, new Point(rect.X + 5, textY));
            return rect;
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!_showHunkButtons
                || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                || _mode != DiffViewMode.Inline)
            {
                return;
            }

            var point = e.GetPosition(this);
            foreach (var target in _hunkHitTargets)
            {
                if (!target.Rect.Contains(point))
                {
                    continue;
                }

                e.Handled = true;
                if (target.IsDiscard)
                {
                    DiscardHunkRequested?.Invoke(this, target.Hunk);
                }
                else
                {
                    StageHunkRequested?.Invoke(this, target.Hunk);
                }

                return;
            }
        }

        private void RenderSideBySide(DrawingContext context)
        {
            _hunkHitTargets.Clear();
            if (_rows.Count == 0)
            {
                return;
            }

            EnsureThemeBrushes();
            var foreground = _foreground;
            var muted = _muted;
            var addedBackground = _addedBackground;
            var removedBackground = _removedBackground;
            var hunkBackground = _hunkBackground;
            var paneBackground = _paneBackground;
            var borderBrush = _borderBrush;

            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var viewportHeight = ViewportHeight();
            var first = Math.Max(0, (int)Math.Floor(offsetY / _rowHeight));
            var last = Math.Min(_rows.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / _rowHeight));
            var width = Bounds.Width;
            var columnWidth = Math.Floor(width / 2.0);
            var rightWidth = Math.Max(0, width - columnWidth);
            var leftTextLeft = _gutterWidth + _markerWidth + 8.0;
            var rightTextLeft = columnWidth + _gutterWidth + _markerWidth + 8.0;

            for (var i = first; i <= last; i++)
            {
                var row = _rows[i];
                var y = i * _rowHeight;

                if (row.Left?.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader)
                {
                    context.DrawRectangle(hunkBackground, null, new Rect(0, y, width, _rowHeight));
                    if (!_sideCache.TryGetValue(i, out var headerTexts))
                    {
                        if (_sideCache.Count >= MaxCachedLineSets)
                        {
                            _sideCache.Clear();
                        }

                        var isFileHeader = row.Left.Kind == DiffLineKind.FileHeader;
                        headerTexts = new CachedSideBySideTexts(
                            null,
                            CreateText(row.Left.Text, isFileHeader ? foreground : muted, isFileHeader),
                            null,
                            null,
                            null,
                            null);
                        _sideCache.Add(i, headerTexts);
                    }

                    var headerText = headerTexts.LeftBody!;
                    var headerTextY = y + ((_rowHeight - _textHeight) / 2);
                    using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, width - leftTextLeft), _rowHeight)))
                    {
                        context.DrawText(headerText, new Point(leftTextLeft, headerTextY));
                    }

                    continue;
                }

                if (row.Left?.Kind == DiffLineKind.Message)
                {
                    var messageText = CreateText(row.Left.Text, muted);
                    var messageX = Math.Max(0, (width - messageText.Width) / 2);
                    var messageY = y + ((_rowHeight - messageText.Height) / 2);
                    context.DrawText(messageText, new Point(messageX, messageY));
                    continue;
                }

                if (row.Left is null)
                {
                    context.DrawRectangle(paneBackground, null, new Rect(0, y, columnWidth, _rowHeight));
                }
                else if (row.Left.Kind == DiffLineKind.Removed)
                {
                    context.DrawRectangle(removedBackground, null, new Rect(0, y, columnWidth, _rowHeight));
                }
                else if (row.Left.Kind == DiffLineKind.Added)
                {
                    context.DrawRectangle(addedBackground, null, new Rect(0, y, columnWidth, _rowHeight));
                }

                if (row.Right is null)
                {
                    context.DrawRectangle(paneBackground, null, new Rect(columnWidth, y, rightWidth, _rowHeight));
                }
                else if (row.Right.Kind == DiffLineKind.Added)
                {
                    context.DrawRectangle(addedBackground, null, new Rect(columnWidth, y, rightWidth, _rowHeight));
                }
                else if (row.Right.Kind == DiffLineKind.Removed)
                {
                    context.DrawRectangle(removedBackground, null, new Rect(columnWidth, y, rightWidth, _rowHeight));
                }

                if (!_sideCache.TryGetValue(i, out var texts))
                {
                    if (_sideCache.Count >= MaxCachedLineSets)
                    {
                        _sideCache.Clear();
                    }

                    texts = new CachedSideBySideTexts(
                        row.Left?.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        row.Left is { } leftLine ? CreateText(leftLine.Text, foreground) : null,
                        row.Right?.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        row.Right is { } rightLine ? CreateText(rightLine.Text, foreground) : null,
                        row.Left is { } markedLeft ? CreateMarker(markedLeft.Kind) : null,
                        row.Right is { } markedRight ? CreateMarker(markedRight.Kind) : null);
                    _sideCache.Add(i, texts);
                }

                var textY = y + ((_rowHeight - _textHeight) / 2);

                if (texts.LeftNumber is not null)
                {
                    context.DrawText(texts.LeftNumber, new Point(_gutterWidth - 6 - texts.LeftNumber.Width, textY));
                }

                if (texts.LeftMarker is not null)
                {
                    context.DrawText(texts.LeftMarker, new Point(_gutterWidth + 4, textY));
                }

                if (texts.RightMarker is not null)
                {
                    context.DrawText(texts.RightMarker, new Point(columnWidth + _gutterWidth + 4, textY));
                }

                if (texts.LeftBody is not null)
                {
                    using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, columnWidth - leftTextLeft), _rowHeight)))
                    {
                        context.DrawText(texts.LeftBody, new Point(leftTextLeft, textY));
                    }
                }

                if (texts.RightNumber is not null)
                {
                    context.DrawText(texts.RightNumber, new Point(columnWidth + _gutterWidth - 6 - texts.RightNumber.Width, textY));
                }

                if (texts.RightBody is not null)
                {
                    using (context.PushClip(new Rect(rightTextLeft, y, Math.Max(0, width - rightTextLeft), _rowHeight)))
                    {
                        context.DrawText(texts.RightBody, new Point(rightTextLeft, textY));
                    }
                }
            }

            if (columnWidth > 0 && columnWidth < width)
            {
                context.DrawRectangle(borderBrush, null, new Rect(columnWidth, 0, 1, Bounds.Height));
            }
        }

        private double ViewportHeight()
        {
            var viewportHeight = _scrollViewer?.Viewport.Height ?? Bounds.Height;
            return viewportHeight <= 0 ? Bounds.Height : viewportHeight;
        }

        private void EnsureThemeBrushes()
        {
            var dark = ActualThemeVariant == ThemeVariant.Dark;
            if (_cachedDarkTheme == dark)
            {
                return;
            }

            _cachedDarkTheme = dark;
            _textCache.Clear();
            _sideCache.Clear();
            _foreground = FindBrush("WpTextBrush", Brushes.Black);
            _muted = FindBrush("WpMutedBrush", Brushes.Gray);
            _addedBackground = FindBrush("WpAddBgBrush", Brushes.Transparent);
            _removedBackground = FindBrush("WpDelBgBrush", Brushes.Transparent);
            _hunkBackground = FindBrush("WpHunkBrush", Brushes.Transparent);
            _paneBackground = FindBrush("WpPaneBrush", Brushes.Transparent);
            _borderBrush = FindBrush("WpBorderBrush", Brushes.Gray);
            _buttonBackground = FindBrush("WpCardBrush", Brushes.White);
            _addedMarker = FindBrush("WpOkBrush", Brushes.Green);
            _removedMarker = FindBrush("WpDangerBrush", Brushes.Red);
        }

        private FormattedText? CreateMarker(DiffLineKind kind) => kind switch
        {
            DiffLineKind.Added => CreateText("+", _addedMarker, bold: true),
            DiffLineKind.Removed => CreateText("-", _removedMarker, bold: true),
            _ => null,
        };

        private FormattedText CreateText(string text, IBrush foreground, bool bold = false)
        {
            if (text.Contains('\r'))
            {
                text = text.Replace("\r", string.Empty);
            }

            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                bold ? _boldTypeface : _typeface,
                _fontSize,
                foreground);
        }

        private IBrush FindBrush(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
                ? brush
                : fallback;

        private readonly record struct CachedLineTexts(
            FormattedText? OldLine,
            FormattedText? NewLine,
            FormattedText Body,
            FormattedText? Marker);

        private readonly record struct CachedSideBySideTexts(
            FormattedText? LeftNumber,
            FormattedText? LeftBody,
            FormattedText? RightNumber,
            FormattedText? RightBody,
            FormattedText? LeftMarker,
            FormattedText? RightMarker);

        private readonly record struct HunkHitTarget(Rect Rect, HunkItem Hunk, bool IsDiscard);
    }
}
