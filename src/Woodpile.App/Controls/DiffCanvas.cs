using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Styling;
using Woodpile.App.Highlighting;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Controls;

internal sealed partial class DiffCanvas : Control
{
    private const int MaxCachedLineSets = 256;
    private const double NumberPadding = 6.0;
    private const double MarkerPadding = 4.0;
    private const double TextGap = 8.0;

    private readonly Dictionary<int, CachedLineTexts> _textCache = new();
    private readonly Dictionary<int, CachedSideBySideTexts> _sideCache = new();
    private readonly List<HunkHitTarget> _hunkHitTargets = [];
    private readonly DiffSelection _selection = new();
    private readonly DiffTextSelection _textSelection = new();
    private readonly DiffChangeNavigator _changes = new();
    private IBrush _currentChangeMarker = Brushes.Transparent;
    private readonly Dictionary<(SyntaxColor Color, bool OnMark), (SyntaxColor Drawn, TextRunProperties Style)> _syntaxStyles = [];
    private IReadOnlyList<Rgb> _syntaxBackgrounds = [];
    private IReadOnlyList<Rgb> _wordBackgrounds = [];
    private bool _onScreen;
    private readonly List<int> _lineHeaders = [];
    private readonly List<int> _rowHeaders = [];
    private readonly List<Visual> _watched = [];
    private DiffSyntax? _syntax;
    private bool _covered;
    private bool _selectsLines;
    private double? _charWidth;
    private MenuItem? _copyItem;
    private readonly ContextMenu? _contextMenu;
    private IReadOnlyList<int> _selectedIndexes = [];
    private bool _dragging;
    private IReadOnlyList<DiffLine> _lines = [];
    private IReadOnlyList<SideBySideRow> _rows = [];
    private readonly Dictionary<int, List<TextRange>> _findMatches = [];
    private readonly Dictionary<DiffLine, int> _lineIndexes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DiffLine, int> _findRows = new(ReferenceEqualityComparer.Instance);
    private IBrush _findBackground = Brushes.Transparent;
    private IBrush _findCurrentBrush = Brushes.Transparent;
    private (int Line, int Start, int Length)? _currentFind;
    private readonly List<Rect> _drawnFindMarks = [];
    private DiffWordMarks _wordMarks = new([], []);
    private IBrush _addedWordBackground = Brushes.Transparent;
    private IBrush _removedWordBackground = Brushes.Transparent;
    private int _numberDigits;
    private IReadOnlyList<HunkItem> _hunks = [];
    private bool _showHunkButtons;
    private string? _hunkActionsBlockedReason;
    private string? _discardHunkBlockedReason;
    private Rect _toolTipRect;
    private bool _toolTipBelowStart;
    private DiffViewMode _mode = DiffViewMode.Inline;
    private ScrollViewer? _scrollViewer;
    private bool? _cachedDarkTheme;
    private IBrush _foreground = Brushes.Black;
    private IBrush _muted = Brushes.Gray;
    private IBrush _addedBackground = Brushes.Transparent;
    private IBrush _removedBackground = Brushes.Transparent;
    private IBrush _hunkBackground = Brushes.Transparent;
    private IBrush _selectionBackground = Brushes.Transparent;
    private IBrush _paneBackground = Brushes.Transparent;
    private IBrush _borderBrush = Brushes.Gray;
    private IBrush _buttonBackground = Brushes.Transparent;
    private IBrush _addedMarker = Brushes.Green;
    private IBrush _removedMarker = Brushes.Red;
    private Typeface _typeface = new(FontSafety.DefaultDiffFamily);
    private Typeface _boldTypeface = new(FontSafety.DefaultDiffFamily, FontStyle.Normal, FontWeight.SemiBold);
    private double _fontSize = 13.0;
    private double _normalRowHeight = 18.0;
    private double _rowHeight = 18.0;
    private bool _compactLineHeight;
    private (int Row, double Fraction, double Offset)? _scrollAnchor;
    private bool _applyingScrollAnchor;
    private DiffRowLayout _layout;
    private double _textHeight = 18.0;
    private double _gutterWidth = 48.0;
    private double _markerWidth = 8.0;
    private double _textLeft = 104.0;
    private double _sideTextLeft = 64.0;

    public DiffCanvas()
    {
        _layout = new DiffRowLayout(0, _rowHeight);
        Focusable = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _dragging = false;
        PointerExited += (_, _) => CloseDrawnToolTip();
        // The hunk buttons and file names are drawn, not controls, so their tooltips open by hand.
        ToolTip.SetServiceEnabled(this, false);
        ToolTip.SetPlacement(this, PlacementMode.Custom);
        ToolTip.SetCustomPopupPlacementCallback(this, placement =>
        {
            // Avalonia reads this rectangle in window coordinates, not in the coordinates of this control.
            var origin = TopLevel.GetTopLevel(this) is { } topLevel
                ? this.TranslatePoint(_toolTipRect.Position, topLevel)
                : null;
            placement.AnchorRectangle = new Rect(origin ?? _toolTipRect.Position, _toolTipRect.Size);
            placement.Anchor = _toolTipBelowStart ? PopupAnchor.BottomLeft : PopupAnchor.BottomRight;
            placement.Gravity = _toolTipBelowStart ? PopupGravity.BottomRight : PopupGravity.BottomLeft;
            placement.Offset = new Point(0, 4);
        });
        Cursor = new Cursor(StandardCursorType.Ibeam);
        ContextMenu = _contextMenu = BuildContextMenu();
        SetFont(null, Settings.UiSettings.DefaultDiffFontSize);
    }

    public event EventHandler<HunkItem>? StageHunkRequested;

    public event EventHandler<HunkItem>? DiscardHunkRequested;

    public event EventHandler? SelectionChanged;

    public event EventHandler? StageSelectedLinesRequested;

    public event EventHandler? ChangeNavigationChanged;

    public IReadOnlyList<int> SelectedLineIndexes => _selectedIndexes;

    public int ColoredTextCount { get; private set; }

    public IEnumerable<Rect> DrawnWordMarks => _textCache.Values.SelectMany(texts => texts.Marks ?? [])
        .Concat(_sideCache.Values.SelectMany(texts => (texts.LeftMarks ?? []).Concat(texts.RightMarks ?? [])));

    public IReadOnlyList<Rect> DrawnFindMarks => _drawnFindMarks;

    public double NumberColumnWidth => _gutterWidth;

    public IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _syntaxStyles.Values.Select(style => style.Drawn).ToArray();

    public bool HasDrawnItsLines { get; private set; }

    public double RowHeight => _rowHeight;

    public double HunkHeaderRowHeight => _normalRowHeight;

    public double TextHeight => _textHeight;

    public double RowTop(int row) => _layout.TopOf(row);

    public double RowHeightOf(int row) => _layout.HeightOf(row);

    public Typeface BoldTypeface => _boldTypeface;

    public double TextSize => _fontSize;

    public IEnumerable<string> DrawnHeaderNames => _headerNames
        .Select(entry => DiffFileHeader.Shown(DrawnText(entry.Key.Text), entry.Value.Cut));

    public int RowAt(double y) => _layout.RowAt(y);

    public (int Start, int Count)? CurrentChange => _changes.Current;

    public IReadOnlyList<Rect> HunkButtonRects => _hunkHitTargets.Select(target => target.Rect).ToArray();

    public bool SelectsLines
    {
        get => _selectsLines;
        set
        {
            if (_selectsLines == value)
            {
                return;
            }

            _selectsLines = value;
            _textSelection.Clear();
            _selection.Clear();
            NotifySelectionChanged();
            Cursor = value ? null : new Cursor(StandardCursorType.Ibeam);
            ContextMenu = value ? null : _contextMenu;
            InvalidateVisual();
        }
    }

    public void ClearSelection()
    {
        _selection.Clear();
        NotifySelectionChanged();
    }

    public IReadOnlyList<HunkItem> Hunks
    {
        get => _hunks;
        set
        {
            _hunks = value;
            CloseDrawnToolTip();
            InvalidateVisual();
        }
    }

    public string? HunkActionsBlockedReason
    {
        set
        {
            _hunkActionsBlockedReason = value;
            CloseDrawnToolTip();
            InvalidateVisual();
        }
    }

    public string? DiscardHunkBlockedReason
    {
        set
        {
            _discardHunkBlockedReason = value;
            CloseDrawnToolTip();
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
            HasDrawnItsLines = false;
            _scrollAnchor = null;

            // A click before the next render must not hit a button of the old lines.
            _hunkHitTargets.Clear();
            if (value.Count == 0 && _scrollViewer is not null)
            {
                _scrollViewer.Offset = default;
            }

            CloseDrawnToolTip();
            _rows = SideBySideBuilder.Build(value);
            _lineIndexes.Clear();
            _findRows.Clear();
            _findMatches.Clear();
            _wordMarks = new DiffWordMarks(value, _rows);
            _numberDigits = NumberDigits(value);
            UpdateColumns();
            FindFileHeaders();
            BuildLayout();
            SetSyntax((value as SyntaxDiffLines)?.Syntax);
            _selection.Clear();
            _textSelection.Clear();
            NotifySelectionChanged();
            ClearTextCaches();
            FindChangeGroups();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    // Something is over the view. It still renders, but nobody sees it, so it asks for no colors.
    public bool IsCovered
    {
        set
        {
            if (_covered == value)
            {
                return;
            }

            _covered = value;
            if (value)
            {
                _syntax?.Hide();
            }
            else
            {
                InvalidateVisual();
            }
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
            _textSelection.Clear();
            _scrollAnchor = null;
            if (_mode != DiffViewMode.Inline)
            {
                _selection.Clear();
                NotifySelectionChanged();
            }

            ClearTextCaches();
            BuildLayout();
            FindChangeGroups();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public bool CompactLineHeight
    {
        get => _compactLineHeight;
        set
        {
            if (_compactLineHeight == value)
            {
                return;
            }

            if (_scrollAnchor is null)
            {
                CaptureScrollAnchor();
            }

            _compactLineHeight = value;
            UpdateRowHeight();
            BuildLayout();
            _changes.Reanchor(MaxScrollOffset, _layout);
            _hunkHitTargets.Clear();
            CloseDrawnToolTip();
            InvalidateMeasure();
            InvalidateVisual();
            ScheduleScrollAnchor();
            ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetFont(Typeface? typeface, double fontSize)
    {
        var size = Math.Clamp(fontSize is > 0 and < 100 ? fontSize : Settings.UiSettings.DefaultDiffFontSize, 6.0, 48.0);
        _typeface = FontSafety.EnsureTypeface(typeface, FontSafety.DefaultDiffFamily);
        _boldTypeface = DiffFileHeader.Bold(_typeface);
        _fontSize = size;
        _textHeight = new FormattedText(
            "Ag",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _typeface,
            _fontSize,
            Brushes.Black).Height;
        _normalRowHeight = Math.Max(10.0, Math.Ceiling(size * 1.55));
        UpdateRowHeight();
        _scrollAnchor = null;
        _markerWidth = Math.Ceiling(new FormattedText(
            "+",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _boldTypeface,
            _fontSize,
            Brushes.Black).Width);
        _charWidth = null;
        UpdateColumns();
        BuildLayout();
        ClearTextCaches();
        _hunkHitTargets.Clear();
        CloseDrawnToolTip();
        _changes.Forget();
        InvalidateMeasure();
        InvalidateVisual();
        ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateRowHeight()
    {
        _rowHeight = _compactLineHeight
            ? Math.Max(_textHeight, Math.Ceiling(_fontSize * 1.3))
            : _normalRowHeight;
    }

    private void CaptureScrollAnchor()
    {
        if (_scrollViewer is null || _layout.RowCount == 0)
        {
            _scrollAnchor = null;
            return;
        }

        var offset = _scrollViewer.Offset.Y;
        if (offset <= 0)
        {
            _scrollAnchor = _changes.CurrentStartRow is not null ? (0, 0, 0) : null;
            return;
        }

        var row = _layout.RowAt(offset);
        if (row < 0)
        {
            _scrollAnchor = null;
            return;
        }

        var height = _layout.HeightOf(row);
        _scrollAnchor = (
            row,
            height > 0 ? Math.Clamp((offset - _layout.TopOf(row)) / height, 0, 1) : 0,
            offset);
    }

    private void ScheduleScrollAnchor()
    {
        if (_scrollAnchor is not null)
        {
            Dispatcher.UIThread.Post(ApplyScrollAnchor, DispatcherPriority.Loaded);
        }
    }

    private void ApplyScrollAnchor()
    {
        if (_scrollAnchor is not { } anchor || _scrollViewer is null || _applyingScrollAnchor)
        {
            return;
        }

        if (anchor.Row >= _layout.RowCount)
        {
            _scrollAnchor = null;
            return;
        }

        var layoutHeight = _layout.TotalHeight;
        var viewportHeight = _scrollViewer.Viewport.Height;
        var extentHeight = _scrollViewer.Extent.Height;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var tolerance = (1.0 / Math.Max(scale, 0.01)) + 0.01;
        var offset = _scrollViewer.Offset.Y;
        var max = Math.Max(0, layoutHeight - viewportHeight);
        if (Math.Abs(offset - anchor.Offset) > 0.5)
        {
            _scrollAnchor = null;
            return;
        }

        var expectedExtent = Math.Max(layoutHeight, viewportHeight);
        var settled = Math.Abs(extentHeight - expectedExtent) <= tolerance
            || (layoutHeight <= viewportHeight + tolerance && extentHeight <= viewportHeight + tolerance);
        if (!settled)
        {
            return;
        }

        var target = max <= 0
            ? 0
            : Math.Clamp(_layout.TopOf(anchor.Row) + (anchor.Fraction * _layout.HeightOf(anchor.Row)), 0, max);
        if (_changes.CurrentStartRow is { } currentStart)
        {
            var rowTop = _layout.TopOf(currentStart);
            var rowBottom = rowTop + _layout.HeightOf(currentStart);
            if (rowTop - StickyInset(currentStart) < target - tolerance || rowBottom > target + viewportHeight + tolerance)
            {
                target = _changes.OffsetForCurrent(max, _layout) ?? target;
            }
        }

        _scrollAnchor = null;
        _changes.AcknowledgeScroll(target);
        if (Math.Abs(offset - target) < 0.01)
        {
            return;
        }

        _applyingScrollAnchor = true;
        try
        {
            _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, target);
        }
        finally
        {
            _applyingScrollAnchor = false;
        }
    }

    private void OnScrollViewerOffsetChanged(ScrollViewer scrollViewer)
    {
        if (_scrollAnchor is not { } anchor || _applyingScrollAnchor)
        {
            return;
        }

        var offset = scrollViewer.Offset.Y;
        if (Math.Abs(offset - anchor.Offset) <= 0.5)
        {
            return;
        }

        // The scroll viewer changes the offset after it updates the extent on a layout clamp.
        var max = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        _scrollAnchor = Math.Abs(offset - Math.Clamp(anchor.Offset, 0, max)) <= 0.5
            ? anchor with { Offset = offset }
            : null;
    }

    // The number columns fit the largest number of the whole diff, so they do not move on scroll.
    private void UpdateColumns()
    {
        var numbers = _numberDigits == 0 ? 0 : Math.Ceiling(_numberDigits * CharWidth) + (NumberPadding * 2);
        _gutterWidth = Math.Max(MonoTextMetrics.GutterWidth(_fontSize), numbers);
        var markerArea = MarkerPadding + _markerWidth + TextGap;
        _textLeft = (_gutterWidth * 2) + markerArea;
        _sideTextLeft = _gutterWidth + markerArea;
    }

    private static int NumberDigits(IReadOnlyList<DiffLine> lines)
    {
        var largest = 0;
        foreach (var line in lines)
        {
            largest = Math.Max(largest, Math.Max(line.OldNo ?? 0, line.NewNo ?? 0));
        }

        return largest == 0 ? 0 : largest.ToString(CultureInfo.InvariantCulture).Length;
    }

    public void Attach(ScrollViewer scrollViewer)
    {
        _scrollViewer = scrollViewer;
        scrollViewer.LayoutUpdated += (_, _) => ScheduleScrollAnchor();
        scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => _scrollAnchor = null, RoutingStrategies.Tunnel);
        scrollViewer.PropertyChanged += (_, change) =>
        {
            if (change.Property == ScrollViewer.OffsetProperty)
            {
                OnScrollViewerOffsetChanged(scrollViewer);
            }
        };
        scrollViewer.ScrollChanged += (_, _) =>
        {
            if (_scrollAnchor is null)
            {
                _changes.Scrolled(scrollViewer.Offset.Y);
            }

            ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
            CloseDrawnToolTip();
            InvalidateVisual();
        };
    }

    // A hidden diff stops its work. The next render asks for what is still missing. Avalonia has no
    // public event for the effective visibility, so the canvas listens to each parent.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _onScreen = true;
        if (_syntax is not null)
        {
            // The settings can have changed while the view was not on screen.
            _syntax.SettingsChanged += OnSyntaxChanged;
            ClearTextCaches();
        }

        _watched.AddRange(this.GetSelfAndVisualAncestors());
        foreach (var visual in _watched)
        {
            visual.PropertyChanged += OnVisibilityChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var visual in _watched)
        {
            visual.PropertyChanged -= OnVisibilityChanged;
        }

        _watched.Clear();
        _onScreen = false;
        if (_syntax is not null)
        {
            _syntax.SettingsChanged -= OnSyntaxChanged;
            _syntax.Hide();
        }
    }

    private void OnVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != IsVisibleProperty)
        {
            return;
        }

        if (change.GetNewValue<bool>())
        {
            InvalidateVisual();
        }
        else
        {
            _syntax?.Hide();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        return new Size(width, _layout.TotalHeight);
    }

    public override void Render(DrawingContext context)
    {
        _drawnFindMarks.Clear();
        base.Render(context);

        if (_mode == DiffViewMode.SideBySide)
        {
            RenderSideBySide(context);
        }
        else
        {
            RenderInline(context);
        }

        // With the whole diff on screen nothing scrolls, so the arrows need a mark to show where they are.
        if (_changes.Current is { } current)
        {
            var top = _layout.TopOf(current.Start);
            var bottom = _layout.TopOf(current.Start + current.Count);
            context.DrawRectangle(_currentChangeMarker, null, new Rect(0, top, 3, bottom - top));
        }

        DrawStickyHeader(context);
    }

    public bool CanGoToChange(int direction) => _changes.CanMove(direction, ScrollOffset, MaxScrollOffset, _layout);

    public void SetFindMatches(IReadOnlyList<(int Line, int Start, int Length)> matches, int current)
    {
        _findMatches.Clear();
        _currentFind = current >= 0 && current < matches.Count ? matches[current] : null;
        if (matches.Count > 0 && _lineIndexes.Count == 0)
        {
            for (var index = 0; index < _lines.Count; index++)
            {
                _lineIndexes.TryAdd(_lines[index], index);
            }

            for (var row = 0; row < _rows.Count; row++)
            {
                if (_rows[row].Left is { } left)
                {
                    _findRows.TryAdd(left, row);
                }

                if (_rows[row].Right is { } right)
                {
                    _findRows.TryAdd(right, row);
                }
            }
        }

        foreach (var (line, start, length) in matches)
        {
            if (!_findMatches.TryGetValue(line, out var ranges))
            {
                ranges = [];
                _findMatches.Add(line, ranges);
            }

            ranges.Add(new TextRange(start, length));
        }

        InvalidateVisual();
    }

    public void SetCurrentFind((int Line, int Start, int Length) match)
    {
        _currentFind = match;
        InvalidateVisual();
    }

    public void ShowFindLine(int line)
    {
        if (_scrollViewer is null || line < 0 || line >= _lines.Count)
        {
            return;
        }

        var row = _mode == DiffViewMode.Inline ? line : _findRows.GetValueOrDefault(_lines[line], -1);
        if (row < 0)
        {
            return;
        }

        _scrollAnchor = null;
        var top = _layout.TopOf(row) - StickyInset(row);
        var bottom = _layout.TopOf(row) + _layout.HeightOf(row);
        var offset = _scrollViewer.Offset.Y;
        if (top < offset)
        {
            offset = top;
        }
        else if (bottom > offset + ViewportHeight())
        {
            offset = bottom - ViewportHeight();
        }

        _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, Math.Clamp(offset, 0, MaxScrollOffset));
        InvalidateVisual();
    }

    public void GoToChange(int direction)
    {
        _scrollAnchor = null;
        if (_scrollViewer is null || _changes.Move(direction, ScrollOffset, MaxScrollOffset, _layout) is not { } offset)
        {
            return;
        }

        _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, offset);
        InvalidateVisual();
        ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
    }

    private double ScrollOffset => _scrollViewer?.Offset.Y ?? 0;

    // From the layout, because the scroll viewer learns a new height only with the next layout.
    private double MaxScrollOffset => Math.Max(0, _layout.TotalHeight - ViewportHeight());

    private void FindChangeGroups()
    {
        _changes.Reset(RowCount(), IsChangedRow);
        ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsChangedRow(int row) => _mode == DiffViewMode.SideBySide
        ? IsChanged(_rows[row].Left) || IsChanged(_rows[row].Right)
        : IsChanged(_lines[row]);

    private static bool IsChanged(DiffLine? line) => line?.Kind is DiffLineKind.Added or DiffLineKind.Removed;

    private void RenderInline(DrawingContext context)
    {
        _hunkHitTargets.Clear();
        if (_lines.Count == 0)
        {
            return;
        }

        HasDrawnItsLines = true;
        EnsureThemeBrushes();
        var foreground = _foreground;
        var muted = _muted;
        var addedBackground = _addedBackground;
        var removedBackground = _removedBackground;
        var hunkBackground = _hunkBackground;
        var selectionBackground = _selectionBackground;
        var buttonBackground = _buttonBackground;
        var borderBrush = _borderBrush;
        var buttonPen = new Pen(borderBrush, 1);

        var offsetY = _scrollViewer?.Offset.Y ?? 0;
        var viewportHeight = ViewportHeight();
        var (first, last) = RowsInView(offsetY, viewportHeight);
        var width = Bounds.Width;
        ShowSyntax(_lineHeaders, first, last);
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
            var y = _layout.TopOf(i);
            var height = _layout.HeightOf(i);

            if (line.Kind == DiffLineKind.FileHeader)
            {
                DrawFileHeader(context, line, i, BarTop(i));
                continue;
            }

            if (line.Kind == DiffLineKind.Added)
            {
                context.DrawRectangle(addedBackground, null, new Rect(0, y, width, height));
            }
            else if (line.Kind == DiffLineKind.Removed)
            {
                context.DrawRectangle(removedBackground, null, new Rect(0, y, width, height));
            }
            else if (line.Kind == DiffLineKind.HunkHeader)
            {
                context.DrawRectangle(hunkBackground, null, new Rect(0, y, width, height));
            }

            if (!_textCache.TryGetValue(i, out var texts))
            {
                if (_textCache.Count >= MaxCachedLineSets)
                {
                    ClearInlineCache();
                }

                var bodyBrush = line.Kind is DiffLineKind.HunkHeader or DiffLineKind.Message ? muted : foreground;
                var file = FileAt(_lineHeaders, i);
                var oldSide = line.Kind == DiffLineKind.Removed;
                var colored = CreateColored(line, file, oldSide, _wordMarks.ForLine(i), out var marks);
                texts = new CachedLineTexts(
                    line.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                    line.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                    CreateText(line.Text, bodyBrush),
                    CreateMarker(line.Kind),
                    colored,
                    marks);
                _textCache.Add(i, texts);
            }

            var textY = y + ((height - _textHeight) / 2);
            var headerTextRight = width;

            if (texts.Marks is not null)
            {
                using (context.PushClip(new Rect(_textLeft, y, Math.Max(0, width - _textLeft), height)))
                {
                    DrawMarks(context, texts.Marks, line.Kind, _textLeft, y, height);
                }
            }

            if (_selection.Contains(i))
            {
                context.DrawRectangle(selectionBackground, null, new Rect(0, y, width, height));
            }

            if (line.Kind == DiffLineKind.Message)
            {
                var messageX = Math.Max(0, (width - texts.Body.Width) / 2);
                DrawFindMatches(context, line, i, messageX, y, height);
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
                    var buttonHeight = Math.Max(0, height - 2);
                    var discardLabel = CreateText("Discard hunk", foreground);
                    var stageLabel = CreateText(hunk.Label, foreground);
                    using var dimmed = context.PushOpacity(_hunkActionsBlockedReason is null ? 1 : 0.45);
                    Rect discardRect;
                    using (context.PushOpacity(_hunkActionsBlockedReason is null && _discardHunkBlockedReason is not null ? 0.45 : 1))
                    {
                        discardRect = PlaceHunkButton(context, buttonPen, buttonBackground, discardLabel, width - 8, buttonY, buttonHeight);
                    }

                    var stageRect = PlaceHunkButton(context, buttonPen, buttonBackground, stageLabel, discardRect.X - 6, buttonY, buttonHeight);
                    headerTextRight = stageRect.X - 8;
                    _hunkHitTargets.Add(new HunkHitTarget(stageRect, hunk, IsDiscard: false));
                    _hunkHitTargets.Add(new HunkHitTarget(discardRect, hunk, IsDiscard: true));
                }
            }

            if (texts.OldLine is not null)
            {
                context.DrawText(texts.OldLine, new Point(_gutterWidth - NumberPadding - texts.OldLine.Width, textY));
            }

            if (texts.NewLine is not null)
            {
                context.DrawText(texts.NewLine, new Point((_gutterWidth * 2) - NumberPadding - texts.NewLine.Width, textY));
            }

            if (texts.Marker is not null)
            {
                context.DrawText(texts.Marker, new Point((_gutterWidth * 2) + MarkerPadding, textY));
            }

            var textWidth = Math.Max(0, headerTextRight - _textLeft);
            using (context.PushClip(new Rect(_textLeft, y, textWidth, height)))
            {
                DrawFindMatches(context, line, i, _textLeft, y, height);
                DrawTextSelection(context, i, DiffSide.Left, _textLeft, y);
                DrawBody(context, texts.Body, texts.Colored, new Point(_textLeft, textY));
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

    private void RenderSideBySide(DrawingContext context)
    {
        _hunkHitTargets.Clear();
        if (_rows.Count == 0)
        {
            return;
        }

        HasDrawnItsLines = true;
        EnsureThemeBrushes();
        var foreground = _foreground;
        var muted = _muted;
        var addedBackground = _addedBackground;
        var removedBackground = _removedBackground;
        var hunkBackground = _hunkBackground;
        var paneBackground = _paneBackground;

        var offsetY = _scrollViewer?.Offset.Y ?? 0;
        var viewportHeight = ViewportHeight();
        var (first, last) = RowsInView(offsetY, viewportHeight);
        var width = Bounds.Width;
        var columnWidth = Math.Floor(width / 2.0);
        var rightWidth = Math.Max(0, width - columnWidth);
        var leftTextLeft = _sideTextLeft;
        var rightTextLeft = columnWidth + _sideTextLeft;
        ShowSyntax(_rowHeaders, first, last);

        for (var i = first; i <= last; i++)
        {
            var row = _rows[i];
            var y = _layout.TopOf(i);
            var height = _layout.HeightOf(i);

            if (row.Left?.Kind == DiffLineKind.FileHeader)
            {
                DrawFileHeader(context, row.Left, FindLineIndex(row.Left), BarTop(i));
                continue;
            }

            if (row.Left?.Kind == DiffLineKind.HunkHeader)
            {
                context.DrawRectangle(hunkBackground, null, new Rect(0, y, width, height));
                if (!_sideCache.TryGetValue(i, out var headerTexts))
                {
                    if (_sideCache.Count >= MaxCachedLineSets)
                    {
                        ClearSideCache();
                    }

                    headerTexts = new CachedSideBySideTexts(
                        null,
                        CreateText(row.Left.Text, muted),
                        null,
                        null,
                        null,
                        null,
                        null,
                        null,
                        null,
                        null);
                    _sideCache.Add(i, headerTexts);
                }

                var headerText = headerTexts.LeftBody!;
                var headerTextY = y + ((height - _textHeight) / 2);
                using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, width - leftTextLeft), height)))
                {
                    DrawFindMatches(context, row.Left, FindLineIndex(row.Left), leftTextLeft, y, height);
                    DrawTextSelection(context, i, null, leftTextLeft, y);
                    context.DrawText(headerText, new Point(leftTextLeft, headerTextY));
                }

                continue;
            }

            if (row.Left?.Kind == DiffLineKind.Message)
            {
                var messageText = CreateText(row.Left.Text, muted);
                var messageX = Math.Max(0, (width - messageText.Width) / 2);
                var messageY = y + ((height - messageText.Height) / 2);
                DrawFindMatches(context, row.Left, FindLineIndex(row.Left), messageX, y, height);
                context.DrawText(messageText, new Point(messageX, messageY));
                continue;
            }

            if (row.Left is null)
            {
                context.DrawRectangle(paneBackground, null, new Rect(0, y, columnWidth, height));
            }
            else if (row.Left.Kind == DiffLineKind.Removed)
            {
                context.DrawRectangle(removedBackground, null, new Rect(0, y, columnWidth, height));
            }
            else if (row.Left.Kind == DiffLineKind.Added)
            {
                context.DrawRectangle(addedBackground, null, new Rect(0, y, columnWidth, height));
            }

            if (row.Right is null)
            {
                context.DrawRectangle(paneBackground, null, new Rect(columnWidth, y, rightWidth, height));
            }
            else if (row.Right.Kind == DiffLineKind.Added)
            {
                context.DrawRectangle(addedBackground, null, new Rect(columnWidth, y, rightWidth, height));
            }
            else if (row.Right.Kind == DiffLineKind.Removed)
            {
                context.DrawRectangle(removedBackground, null, new Rect(columnWidth, y, rightWidth, height));
            }

            if (!_sideCache.TryGetValue(i, out var texts))
            {
                if (_sideCache.Count >= MaxCachedLineSets)
                {
                    ClearSideCache();
                }

                var file = FileAt(_rowHeaders, i);
                var (leftParts, rightParts) = _wordMarks.ForRow(i);
                Rect[]? leftMarks = null;
                Rect[]? rightMarks = null;
                var leftColored = row.Left is { } oldLine ? CreateColored(oldLine, file, oldSide: true, leftParts, out leftMarks) : null;
                var rightColored = row.Right is { } newLine ? CreateColored(newLine, file, oldSide: false, rightParts, out rightMarks) : null;
                texts = new CachedSideBySideTexts(
                    row.Left?.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                    row.Left is { } leftLine ? CreateText(leftLine.Text, foreground) : null,
                    row.Right?.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                    row.Right is { } rightLine ? CreateText(rightLine.Text, foreground) : null,
                    row.Left is { } markedLeft ? CreateMarker(markedLeft.Kind) : null,
                    row.Right is { } markedRight ? CreateMarker(markedRight.Kind) : null,
                    leftColored,
                    rightColored,
                    leftMarks,
                    rightMarks);
                _sideCache.Add(i, texts);
            }

            var textY = y + ((height - _textHeight) / 2);

            if (texts.LeftNumber is not null)
            {
                context.DrawText(texts.LeftNumber, new Point(_gutterWidth - NumberPadding - texts.LeftNumber.Width, textY));
            }

            if (texts.LeftMarker is not null)
            {
                context.DrawText(texts.LeftMarker, new Point(_gutterWidth + MarkerPadding, textY));
            }

            if (texts.RightMarker is not null)
            {
                context.DrawText(texts.RightMarker, new Point(columnWidth + _gutterWidth + MarkerPadding, textY));
            }

            if (texts.LeftBody is not null)
            {
                using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, columnWidth - leftTextLeft), height)))
                {
                    DrawMarks(context, texts.LeftMarks, row.Left!.Kind, leftTextLeft, y, height);
                    DrawFindMatches(context, row.Left, FindLineIndex(row.Left), leftTextLeft, y, height);
                    DrawTextSelection(context, i, DiffSide.Left, leftTextLeft, y);
                    DrawBody(context, texts.LeftBody, texts.LeftColored, new Point(leftTextLeft, textY));
                }
            }

            if (texts.RightNumber is not null)
            {
                context.DrawText(texts.RightNumber, new Point(columnWidth + _gutterWidth - NumberPadding - texts.RightNumber.Width, textY));
            }

            if (texts.RightBody is not null)
            {
                using (context.PushClip(new Rect(rightTextLeft, y, Math.Max(0, width - rightTextLeft), height)))
                {
                    DrawMarks(context, texts.RightMarks, row.Right!.Kind, rightTextLeft, y, height);
                    DrawFindMatches(context, row.Right, FindLineIndex(row.Right), rightTextLeft, y, height);
                    DrawTextSelection(context, i, DiffSide.Right, rightTextLeft, y);
                    DrawBody(context, texts.RightBody, texts.RightColored, new Point(rightTextLeft, textY));
                }
            }
        }

        if (columnWidth > 0 && columnWidth < width)
        {
            DrawColumnDivider(context, columnWidth, first, last);
        }
    }

    private void DrawMarks(
        DrawingContext context,
        Rect[]? marks,
        DiffLineKind kind,
        double textLeft,
        double y,
        double height)
    {
        if (marks is null)
        {
            return;
        }

        var brush = kind == DiffLineKind.Removed ? _removedWordBackground : _addedWordBackground;
        foreach (var mark in marks)
        {
            context.DrawRectangle(brush, null, new Rect(textLeft + mark.X, y, mark.Width, height));
        }
    }

    private int FindLineIndex(DiffLine line) => _lineIndexes.GetValueOrDefault(line, -1);

    /// <param name="cut">The first shown character of a file name that lost its start, else 0.</param>
    private void DrawFindMatches(
        DrawingContext context,
        DiffLine line,
        int index,
        double x,
        double y,
        double height,
        int cut = 0)
    {
        if (!_findMatches.TryGetValue(index, out var ranges))
        {
            return;
        }

        var typeface = line.Kind == DiffLineKind.FileHeader ? _boldTypeface : _typeface;
        var text = DiffFileHeader.Shown(DrawnText(line.Text), cut);
        using var layout = new TextLayout(text, typeface, _fontSize, _foreground);
        foreach (var mark in MarkGeometry.Of(layout.TextLines[0], ShownRanges(line.Text, ranges, cut)))
        {
            var rect = new Rect(x + mark.X, y, mark.Width, height);
            _drawnFindMarks.Add(rect);
            context.DrawRectangle(_findBackground, null, rect);
        }

        if (_currentFind is { } current && current.Line == index)
        {
            var currentRange = new TextRange(current.Start, current.Length);
            foreach (var mark in MarkGeometry.Of(layout.TextLines[0], ShownRanges(line.Text, [currentRange], cut)))
            {
                var rect = new Rect(x + mark.X, y, mark.Width, height);
                context.DrawRectangle(null, new Pen(_findCurrentBrush), rect);
            }
        }
    }

    // A match in the cut start of a file name is shown on the ellipsis, so the search does not look lost.
    private static List<TextRange> ShownRanges(string text, IReadOnlyList<TextRange> parts, int cut)
    {
        var ranges = DrawnRanges(text, parts);
        if (cut == 0)
        {
            return ranges;
        }

        return ranges.ConvertAll(range =>
        {
            var start = Math.Max(0, range.Start - cut + 1);
            var end = Math.Max(1, range.Start + range.Length - cut + 1);
            return new TextRange(start, end - start);
        });
    }

    private (int First, int Last) RowsInView(double offsetY, double viewportHeight)
    {
        var count = _layout.RowCount;
        if (count == 0)
        {
            return (0, -1);
        }

        var first = offsetY < 0 ? 0 : _layout.RowAt(offsetY);
        if (first < 0)
        {
            first = count;
        }

        var bottom = offsetY + viewportHeight;
        int last;
        if (bottom <= 0)
        {
            last = 0;
        }
        else if (bottom >= _layout.TotalHeight)
        {
            last = count - 1;
        }
        else
        {
            var row = _layout.RowAt(bottom);
            last = bottom > _layout.TopOf(row) ? row + 1 : row;
        }

        return (first, Math.Min(count - 1, last));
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
        ClearTextCaches();
        _foreground = FindBrush("WpTextBrush", Brushes.Black);
        _muted = FindBrush("WpMutedBrush", Brushes.Gray);
        _addedBackground = FindBrush("WpAddBgBrush", Brushes.Transparent);
        _removedBackground = FindBrush("WpDelBgBrush", Brushes.Transparent);
        _addedWordBackground = FindBrush("WpAddWordBgBrush", Brushes.Transparent);
        _removedWordBackground = FindBrush("WpDelWordBgBrush", Brushes.Transparent);
        _hunkBackground = FindBrush("WpHunkBrush", Brushes.Transparent);
        _selectionBackground = FindBrush("WpSelectionBrush", Brushes.Transparent);
        _findBackground = FindBrush("WpDiffFindBrush", Brushes.Transparent);
        _findCurrentBrush = FindBrush("WpDiffFindCurrentBrush", Brushes.Transparent);
        _paneBackground = FindBrush("WpPaneBrush", Brushes.Transparent);
        _borderBrush = FindBrush("WpBorderBrush", Brushes.Gray);
        _buttonBackground = FindBrush("WpCardBrush", Brushes.White);
        _addedMarker = FindBrush("WpOkBrush", Brushes.Green);
        _removedMarker = FindBrush("WpDangerBrush", Brushes.Red);
        _currentChangeMarker = FindBrush("WoodpileAccentBrush", Brushes.Gray);
        _wordBackgrounds = SyntaxContrast.WordBackgroundKeys.Select(key =>
        {
            var color = (FindBrush(key, Brushes.White) as ISolidColorBrush)?.Color ?? Colors.White;
            return new Rgb(color.R, color.G, color.B);
        }).ToArray();
        _syntaxBackgrounds = _wordBackgrounds.Take(SyntaxContrast.BackgroundKeys.Count).ToArray();
    }

    private void SetSyntax(DiffSyntax? syntax)
    {
        if (ReferenceEquals(_syntax, syntax))
        {
            return;
        }

        if (_syntax is not null)
        {
            _syntax.Changed -= OnSyntaxChanged;
            _syntax.SettingsChanged -= OnSyntaxChanged;
            _syntax.Hide();
        }

        _syntax = syntax;
        if (syntax is not null)
        {
            syntax.Changed += OnSyntaxChanged;
            if (_onScreen)
            {
                syntax.SettingsChanged += OnSyntaxChanged;
            }
        }
    }

    // New colors or new settings. The new texts have the same size, so only the colors change.
    private void OnSyntaxChanged()
    {
        ClearTextCaches();
        HasDrawnItsLines = false;
        InvalidateVisual();
    }

    // Colors go by file. A diff of several files has a header row before each one.
    private void FindFileHeaders()
    {
        _lineHeaders.Clear();
        for (var i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].Kind == DiffLineKind.FileHeader)
            {
                _lineHeaders.Add(i);
            }
        }

        _rowHeaders.Clear();
        for (var i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].Left?.Kind == DiffLineKind.FileHeader)
            {
                _rowHeaders.Add(i);
            }
        }
    }

    private void BuildLayout()
    {
        var special = new List<(int Row, double Height)>();
        var headerHeight = DiffFileHeader.Height(_fontSize);
        for (var i = 0; i < RowCount(); i++)
        {
            var kind = _mode == DiffViewMode.SideBySide ? _rows[i].Left?.Kind : _lines[i].Kind;
            if (kind == DiffLineKind.FileHeader)
            {
                special.Add((i, i == 0 ? headerHeight : headerHeight + DiffFileHeader.Gap));
            }
            else if (kind == DiffLineKind.HunkHeader)
            {
                special.Add((i, _normalRowHeight));
            }
        }

        _layout = new DiffRowLayout(RowCount(), _rowHeight, special);
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSyntax(List<int> headers, int first, int last)
    {
        if (!_covered)
        {
            _syntax?.Show(FileAt(headers, first), FileAt(headers, last));
        }
    }

    private static int FileAt(List<int> headers, int row)
    {
        var found = headers.BinarySearch(row);
        return Math.Max(0, (found >= 0 ? found + 1 : ~found) - 1);
    }

    private IBrush FindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback;
}
