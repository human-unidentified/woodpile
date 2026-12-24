using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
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

public sealed class DiffViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<DiffLine>?> LinesProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<DiffLine>?>(nameof(Lines));

    public static readonly StyledProperty<DiffViewMode> ModeProperty =
        AvaloniaProperty.Register<DiffViewControl, DiffViewMode>(nameof(Mode), DiffViewMode.Inline);

    public static readonly StyledProperty<bool> IsCoveredProperty =
        AvaloniaProperty.Register<DiffViewControl, bool>(nameof(IsCovered));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<DiffViewControl, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<DiffViewControl, double>(nameof(DiffFontSize), Settings.UiSettings.DefaultDiffFontSize);

    public static readonly StyledProperty<IReadOnlyList<HunkItem>?> HunksProperty =
        AvaloniaProperty.Register<DiffViewControl, IReadOnlyList<HunkItem>?>(nameof(Hunks));

    public static readonly StyledProperty<bool> ShowHunkButtonsProperty =
        AvaloniaProperty.Register<DiffViewControl, bool>(nameof(ShowHunkButtons));

    public static readonly StyledProperty<string?> HunkActionsBlockedReasonProperty =
        AvaloniaProperty.Register<DiffViewControl, string?>(nameof(HunkActionsBlockedReason));

    public static readonly StyledProperty<string?> DiscardHunkBlockedReasonProperty =
        AvaloniaProperty.Register<DiffViewControl, string?>(nameof(DiscardHunkBlockedReason));

    public static readonly StyledProperty<bool> SelectsLinesProperty =
        AvaloniaProperty.Register<DiffViewControl, bool>(nameof(SelectsLines));

    public static readonly DirectProperty<DiffViewControl, IReadOnlyList<int>> SelectedLineIndexesProperty =
        AvaloniaProperty.RegisterDirect<DiffViewControl, IReadOnlyList<int>>(
            nameof(SelectedLineIndexes),
            control => control.SelectedLineIndexes);

    public static readonly DirectProperty<DiffViewControl, bool> CanGoToPreviousChangeProperty =
        AvaloniaProperty.RegisterDirect<DiffViewControl, bool>(
            nameof(CanGoToPreviousChange),
            control => control.CanGoToPreviousChange);

    public static readonly DirectProperty<DiffViewControl, bool> CanGoToNextChangeProperty =
        AvaloniaProperty.RegisterDirect<DiffViewControl, bool>(
            nameof(CanGoToNextChange),
            control => control.CanGoToNextChange);

    private readonly DiffCanvas _canvas;
    private IReadOnlyList<int> _selectedLineIndexes = [];
    private bool _canGoToPreviousChange;
    private bool _canGoToNextChange;

    public DiffViewControl()
    {
        _canvas = new DiffCanvas();
        _canvas.StageHunkRequested += (_, hunk) => StageHunkRequested?.Invoke(this, hunk);
        _canvas.DiscardHunkRequested += (_, hunk) => DiscardHunkRequested?.Invoke(this, hunk);
        _canvas.StageSelectedLinesRequested += (_, _) => StageSelectedLinesRequested?.Invoke(this, EventArgs.Empty);
        _canvas.SelectionChanged += (_, _) =>
        {
            var previous = _selectedLineIndexes;
            _selectedLineIndexes = _canvas.SelectedLineIndexes;
            RaisePropertyChanged(SelectedLineIndexesProperty, previous, _selectedLineIndexes);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        };
        _canvas.ChangeNavigationChanged += (_, _) =>
        {
            SetAndRaise(CanGoToPreviousChangeProperty, ref _canGoToPreviousChange, _canvas.CanGoToChange(-1));
            SetAndRaise(CanGoToNextChangeProperty, ref _canGoToNextChange, _canvas.CanGoToChange(1));
        };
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

    /// <summary>True while another page or an overlay hides the view.</summary>
    public bool IsCovered
    {
        get => GetValue(IsCoveredProperty);
        set => SetValue(IsCoveredProperty, value);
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

    public string? HunkActionsBlockedReason
    {
        get => GetValue(HunkActionsBlockedReasonProperty);
        set => SetValue(HunkActionsBlockedReasonProperty, value);
    }

    public string? DiscardHunkBlockedReason
    {
        get => GetValue(DiscardHunkBlockedReasonProperty);
        set => SetValue(DiscardHunkBlockedReasonProperty, value);
    }

    public bool SelectsLines
    {
        get => GetValue(SelectsLinesProperty);
        set => SetValue(SelectsLinesProperty, value);
    }

    public IReadOnlyList<int> SelectedLineIndexes => _selectedLineIndexes;

    public bool CanGoToPreviousChange => _canGoToPreviousChange;

    public bool CanGoToNextChange => _canGoToNextChange;

    public void GoToPreviousChange() => _canvas.GoToChange(-1);

    public void GoToNextChange() => _canvas.GoToChange(1);

    public event EventHandler<HunkItem>? StageHunkRequested;

    public event EventHandler<HunkItem>? DiscardHunkRequested;

    public event EventHandler? SelectionChanged;

    public event EventHandler? StageSelectedLinesRequested;

    public void ClearSelection() => _canvas.ClearSelection();

    /// <summary>The number of drawn row texts with syntax colors, for tests.</summary>
    internal int ColoredTextCount => _canvas.ColoredTextCount;

    /// <summary>The word marks of the drawn rows, from the start of each text, for tests.</summary>
    internal IReadOnlyList<Rect> DrawnWordMarks => _canvas.DrawnWordMarks.ToList();

    /// <summary>The width of one line number column, for tests.</summary>
    internal double NumberColumnWidth => _canvas.NumberColumnWidth;

    /// <summary>The colors of those texts, for tests.</summary>
    internal IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _canvas.DrawnSyntaxColors;

    /// <summary>The view drew the lines that it has now, for tests.</summary>
    internal bool HasDrawnItsLines => _canvas.HasDrawnItsLines;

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
        else if (change.Property == HunkActionsBlockedReasonProperty)
        {
            _canvas.HunkActionsBlockedReason = HunkActionsBlockedReason;
        }
        else if (change.Property == DiscardHunkBlockedReasonProperty)
        {
            _canvas.DiscardHunkBlockedReason = DiscardHunkBlockedReason;
        }
        else if (change.Property == ModeProperty)
        {
            _canvas.Mode = Mode;
        }
        else if (change.Property == IsCoveredProperty)
        {
            _canvas.IsCovered = IsCovered;
        }
        else if (change.Property == SelectsLinesProperty)
        {
            _canvas.SelectsLines = SelectsLines;
        }
        else if (change.Property == DiffTypefaceProperty || change.Property == DiffFontSizeProperty)
        {
            _canvas.SetFont(DiffTypeface, DiffFontSize);
        }
    }

    private sealed class DiffCanvas : Control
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
        private ContextMenu? _contextMenu;
        private IReadOnlyList<int> _selectedIndexes = [];
        private bool _dragging;
        private IReadOnlyList<DiffLine> _lines = [];
        private IReadOnlyList<SideBySideRow> _rows = [];
        private DiffWordMarks _wordMarks = new([], []);
        private IBrush _addedWordBackground = Brushes.Transparent;
        private IBrush _removedWordBackground = Brushes.Transparent;
        private int _numberDigits;
        private IReadOnlyList<HunkItem> _hunks = [];
        private bool _showHunkButtons;
        private string? _hunkActionsBlockedReason;
        private string? _discardHunkBlockedReason;
        private Rect _blockedToolTipRect;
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
        private double _rowHeight = 18.0;
        private double _textHeight = 18.0;
        private double _gutterWidth = 48.0;
        private double _markerWidth = 8.0;
        private double _textLeft = 104.0;
        private double _sideTextLeft = 64.0;

        public DiffCanvas()
        {
            Focusable = true;
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerCaptureLost += (_, _) => _dragging = false;
            PointerExited += (_, _) => CloseBlockedToolTip();
            // The hunk buttons are drawn, not controls, so the tooltip opens at the drawn button by hand.
            ToolTip.SetServiceEnabled(this, false);
            ToolTip.SetPlacement(this, PlacementMode.Custom);
            ToolTip.SetCustomPopupPlacementCallback(this, placement =>
            {
                // Avalonia reads this rectangle in window coordinates, not in the coordinates of this control.
                var origin = TopLevel.GetTopLevel(this) is { } topLevel
                    ? this.TranslatePoint(_blockedToolTipRect.Position, topLevel)
                    : null;
                placement.AnchorRectangle = new Rect(origin ?? _blockedToolTipRect.Position, _blockedToolTipRect.Size);
                placement.Anchor = PopupAnchor.BottomRight;
                placement.Gravity = PopupGravity.BottomLeft;
                placement.Offset = new Point(0, 4);
            });
            Cursor = new Cursor(StandardCursorType.Ibeam);
            ContextMenu = _contextMenu = BuildContextMenu();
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

        public double NumberColumnWidth => _gutterWidth;

        public IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _syntaxStyles.Values.Select(style => style.Drawn).ToArray();

        public bool HasDrawnItsLines { get; private set; }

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
                CloseBlockedToolTip();
                InvalidateVisual();
            }
        }

        public string? HunkActionsBlockedReason
        {
            set
            {
                _hunkActionsBlockedReason = value;
                CloseBlockedToolTip();
                InvalidateVisual();
            }
        }

        public string? DiscardHunkBlockedReason
        {
            set
            {
                _discardHunkBlockedReason = value;
                CloseBlockedToolTip();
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

                // A click before the next render must not hit a button of the old lines.
                _hunkHitTargets.Clear();
                if (value.Count == 0 && _scrollViewer is not null)
                {
                    _scrollViewer.Offset = default;
                }

                CloseBlockedToolTip();
                _rows = SideBySideBuilder.Build(value);
                _wordMarks = new DiffWordMarks(value, _rows);
                _numberDigits = NumberDigits(value);
                UpdateColumns();
                FindFileHeaders();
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
                if (_mode != DiffViewMode.Inline)
                {
                    _selection.Clear();
                    NotifySelectionChanged();
                }

                ClearTextCaches();
                FindChangeGroups();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public void SetFont(Typeface? typeface, double fontSize)
        {
            var size = Math.Clamp(fontSize is > 0 and < 100 ? fontSize : Settings.UiSettings.DefaultDiffFontSize, 6.0, 48.0);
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
            _markerWidth = Math.Ceiling(new FormattedText(
                "+",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _boldTypeface,
                _fontSize,
                Brushes.Black).Width);
            _charWidth = null;
            UpdateColumns();
            ClearTextCaches();
            _changes.Forget();
            InvalidateMeasure();
            InvalidateVisual();
            ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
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
            scrollViewer.ScrollChanged += (_, _) =>
            {
                _changes.Scrolled(scrollViewer.Offset.Y);
                ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
                CloseBlockedToolTip();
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
            var count = _mode == DiffViewMode.SideBySide ? _rows.Count : _lines.Count;
            return new Size(width, count * _rowHeight);
        }

        public override void Render(DrawingContext context)
        {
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
                context.DrawRectangle(
                    _currentChangeMarker,
                    null,
                    new Rect(0, current.Start * _rowHeight, 3, current.Count * _rowHeight));
            }
        }

        public bool CanGoToChange(int direction) => _changes.CanMove(direction, ScrollOffset, MaxScrollOffset, _rowHeight);

        public void GoToChange(int direction)
        {
            if (_scrollViewer is null || _changes.Move(direction, ScrollOffset, MaxScrollOffset, _rowHeight) is not { } offset)
            {
                return;
            }

            _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, offset);
            InvalidateVisual();
            ChangeNavigationChanged?.Invoke(this, EventArgs.Empty);
        }

        private double ScrollOffset => _scrollViewer?.Offset.Y ?? 0;

        // From the row count, because the scroll viewer learns a new height only with the next layout.
        private double MaxScrollOffset => Math.Max(0, (RowCount() * _rowHeight) - ViewportHeight());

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
            var first = Math.Max(0, (int)Math.Floor(offsetY / _rowHeight));
            var last = Math.Min(_lines.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / _rowHeight));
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
                        ClearInlineCache();
                    }

                    var bodyBrush = line.Kind is DiffLineKind.HunkHeader or DiffLineKind.Message ? muted : foreground;
                    var bold = line.Kind == DiffLineKind.FileHeader;
                    var file = FileAt(_lineHeaders, i);
                    var oldSide = line.Kind == DiffLineKind.Removed;
                    var colored = CreateColored(line, file, oldSide, _wordMarks.ForLine(i), out var marks);
                    texts = new CachedLineTexts(
                        line.OldNo is { } oldNumber ? CreateText(oldNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        line.NewNo is { } newNumber ? CreateText(newNumber.ToString(CultureInfo.InvariantCulture), muted) : null,
                        CreateText(line.Text, bodyBrush, bold),
                        CreateMarker(line.Kind),
                        colored,
                        marks);
                    _textCache.Add(i, texts);
                }

                var textY = y + ((_rowHeight - _textHeight) / 2);
                var headerTextRight = width;

                if (texts.Marks is not null)
                {
                    using (context.PushClip(new Rect(_textLeft, y, Math.Max(0, width - _textLeft), _rowHeight)))
                    {
                        DrawMarks(context, texts.Marks, line.Kind, _textLeft, y);
                    }
                }

                if (_selection.Contains(i))
                {
                    context.DrawRectangle(selectionBackground, null, new Rect(0, y, width, _rowHeight));
                }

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
                using (context.PushClip(new Rect(_textLeft, y, textWidth, _rowHeight)))
                {
                    DrawTextSelection(context, i, 0, _textLeft, y);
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

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (!_selectsLines)
            {
                PressText(e);
                return;
            }

            if (_mode != DiffViewMode.Inline)
            {
                return;
            }

            var point = e.GetPosition(this);
            if (_showHunkButtons)
            {
                foreach (var target in _hunkHitTargets)
                {
                    if (!target.Rect.Contains(point))
                    {
                        continue;
                    }

                    e.Handled = true;
                    if (BlockedReason(target) is not null)
                    {
                        return;
                    }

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

            var index = RowIndexAt(point.Y);
            if (index < 0)
            {
                return;
            }

            Focus();
            if (e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier))
            {
                _selection.Toggle(index);
            }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                var anchor = _selection.Anchor >= 0 ? _selection.Anchor : index;
                _selection.SetRange(anchor, index);
            }
            else
            {
                _selection.SetSingle(index);
            }

            _dragging = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            NotifySelectionChanged();
        }

        private void UpdateBlockedToolTip(Point point)
        {
            if (_showHunkButtons && _mode == DiffViewMode.Inline)
            {
                foreach (var target in _hunkHitTargets)
                {
                    if (!target.Rect.Contains(point) || BlockedReason(target) is not { } reason)
                    {
                        continue;
                    }

                    if (_blockedToolTipRect != target.Rect)
                    {
                        CloseBlockedToolTip();
                        _blockedToolTipRect = target.Rect;
                        ToolTip.SetTip(this, reason);
                        ToolTip.SetIsOpen(this, true);
                    }

                    return;
                }
            }

            CloseBlockedToolTip();
        }

        private string? BlockedReason(HunkHitTarget target) =>
            _hunkActionsBlockedReason ?? (target.IsDiscard ? _discardHunkBlockedReason : null);

        private void CloseBlockedToolTip()
        {
            _blockedToolTipRect = default;
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetTip(this, null);
        }

        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_dragging)
            {
                UpdateBlockedToolTip(e.GetPosition(this));
                return;
            }

            if (!_selectsLines)
            {
                var textPoint = e.GetPosition(this);
                var row = DragTargetIndex(textPoint.Y);
                if (row >= 0)
                {
                    var before = _textSelection.Caret;
                    _textSelection.Extend(PositionAt(row, textPoint.X, _textSelection.Side));
                    if (_textSelection.Caret != before)
                    {
                        InvalidateVisual();
                    }

                    e.Handled = true;
                }

                return;
            }

            if (_mode != DiffViewMode.Inline)
            {
                return;
            }

            var target = DragTargetIndex(e.GetPosition(this).Y);
            if (target < 0)
            {
                return;
            }

            var anchor = _selection.Anchor >= 0 ? _selection.Anchor : target;
            _selection.SetRange(anchor, target);
            NotifySelectionChanged();
            e.Handled = true;
        }

        private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || _lines.Count == 0)
            {
                return;
            }

            if (!_selectsLines)
            {
                OnTextKeyDown(e);
                return;
            }

            if (_mode != DiffViewMode.Inline)
            {
                return;
            }

            var modifiers = e.KeyModifiers;
            var platform = Shortcuts.PlatformModifier;
            if (modifiers == platform && e.Key == Key.A)
            {
                _selection.SelectAll(_lines.Count);
                NotifySelectionChanged();
                e.Handled = true;
                return;
            }

            if (modifiers == platform && e.Key == Key.C)
            {
                if (_selection.Count == 0)
                {
                    return;
                }

                e.Handled = true;
                _ = CopyToClipboardAsync(DiffSelection.BuildCopyText(_lines, _selection.Indexes));
                return;
            }

            if (modifiers == KeyModifiers.None && e.Key == Key.Escape)
            {
                if (_selection.Count == 0)
                {
                    return;
                }

                _selection.Clear();
                NotifySelectionChanged();
                e.Handled = true;
                return;
            }

            if (modifiers == KeyModifiers.None && e.Key == Key.Enter)
            {
                if (_selection.Count == 0)
                {
                    return;
                }

                e.Handled = true;
                StageSelectedLinesRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (modifiers is KeyModifiers.None or KeyModifiers.Shift && e.Key is Key.Up or Key.Down)
            {
                MoveCaret(e.Key == Key.Down ? 1 : -1, modifiers == KeyModifiers.Shift);
                e.Handled = true;
            }
        }

        private void MoveCaret(int delta, bool extend)
        {
            var count = _lines.Count;
            if (count == 0)
            {
                return;
            }

            var current = _selection.Caret;
            var target = current < 0
                ? (delta > 0 ? 0 : count - 1)
                : Math.Clamp(current + delta, 0, count - 1);
            if (extend)
            {
                var anchor = _selection.Anchor >= 0
                    ? _selection.Anchor
                    : current >= 0 ? current : target;
                _selection.SetRange(anchor, target);
            }
            else
            {
                _selection.SetSingle(target);
            }

            NotifySelectionChanged();
            ScrollIndexIntoView(target);
        }

        private void ScrollIndexIntoView(int index)
        {
            if (_scrollViewer is null || index < 0)
            {
                return;
            }

            var viewport = _scrollViewer.Viewport.Height;
            if (viewport <= 0)
            {
                return;
            }

            var top = index * _rowHeight;
            var bottom = top + _rowHeight;
            var offset = _scrollViewer.Offset;
            var y = offset.Y;
            if (top < y)
            {
                y = top;
            }
            else if (bottom > y + viewport)
            {
                y = bottom - viewport;
            }
            else
            {
                return;
            }

            var max = Math.Max(0, _scrollViewer.Extent.Height - viewport);
            _scrollViewer.Offset = new Vector(offset.X, Math.Clamp(y, 0, max));
        }

        private int RowIndexAt(double y)
        {
            if (_rowHeight <= 0)
            {
                return -1;
            }

            var index = (int)Math.Floor(y / _rowHeight);
            return index >= 0 && index < RowCount() ? index : -1;
        }

        private double CharWidth => _charWidth ??= new FormattedText(
            new string('0', 32),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _typeface,
            _fontSize,
            Brushes.Black).Width / 32;

        private ContextMenu BuildContextMenu()
        {
            var gesture = Shortcuts.PlatformModifier;
            _copyItem = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, gesture) };
            _copyItem.Click += (_, _) => _ = CopyToClipboardAsync(SelectedText());
            var selectAll = new MenuItem { Header = "Select all", InputGesture = new KeyGesture(Key.A, gesture) };
            selectAll.Click += (_, _) => SelectAll();
            var menu = new ContextMenu { ItemsSource = new[] { _copyItem, selectAll } };
            menu.Opening += (_, _) => _copyItem.IsEnabled = !_textSelection.IsEmpty;
            return menu;
        }

        private string SelectedText() => _selectsLines
            ? DiffSelection.BuildCopyText(_lines, _selection.Indexes)
            : _textSelection.BuildText(RowCount(), row => TextAt(row, _textSelection.Side, forCopy: true));

        private void SelectAll()
        {
            if (_selectsLines)
            {
                _selection.SelectAll(_lines.Count);
                NotifySelectionChanged();
                return;
            }

            var side = _textSelection.HasAnchor ? _textSelection.Side : (_mode == DiffViewMode.SideBySide ? 1 : 0);
            _textSelection.SelectAll(side, RowCount());
            InvalidateVisual();
        }

        private void OnTextKeyDown(KeyEventArgs e)
        {
            var platform = Shortcuts.PlatformModifier;
            if (e.KeyModifiers == platform && e.Key == Key.A)
            {
                SelectAll();
                e.Handled = true;
            }
            else if (e.KeyModifiers == platform && e.Key == Key.C && !_textSelection.IsEmpty)
            {
                e.Handled = true;
                _ = CopyToClipboardAsync(SelectedText());
            }
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape && !_textSelection.IsEmpty)
            {
                _textSelection.Clear();
                InvalidateVisual();
                e.Handled = true;
            }
        }

        private void PressText(PointerPressedEventArgs e)
        {
            var point = e.GetPosition(this);
            var row = RowIndexAt(point.Y);
            if (row < 0)
            {
                return;
            }

            Focus();
            var side = _mode == DiffViewMode.SideBySide ? DiffTextSelection.SideAt(point.X, Bounds.Width) : 0;
            if (_textSelection.HasAnchor && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                _textSelection.Extend(PositionAt(row, point.X, _textSelection.Side));
            }
            else if (e.ClickCount >= 2)
            {
                var text = TextAt(row, side) ?? string.Empty;
                text = text[..DiffTextSelection.ContentLength(text)];
                if (e.ClickCount == 2)
                {
                    var column = DiffTextSelection.CharAt(
                        point.X,
                        TextOrigin(row, side),
                        CharWidth,
                        DiffTextSelection.DisplayColumn(text, text.Length));
                    var index = DiffTextSelection.CharIndexAtColumn(text, column);
                    var (start, end) = DiffTextSelection.WordRange(text, index);
                    _textSelection.Set(side, new DiffTextPosition(row, start), new DiffTextPosition(row, end));
                }
                else
                {
                    _textSelection.Set(side, new DiffTextPosition(row, 0), new DiffTextPosition(row, text.Length));
                }
            }
            else
            {
                _textSelection.Begin(side, PositionAt(row, point.X, side));
            }

            _dragging = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            InvalidateVisual();
        }

        private DiffTextPosition PositionAt(int row, double x, int side)
        {
            var text = TextAt(row, side) ?? string.Empty;
            return new DiffTextPosition(row, DiffTextSelection.IndexAt(text, x, TextOrigin(row, side), CharWidth));
        }

        private bool IsFullWidthRow(int row) =>
            _mode == DiffViewMode.SideBySide
            && row >= 0
            && row < _rows.Count
            && _rows[row].Left?.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader or DiffLineKind.Message;

        private double TextOrigin(int row, int side)
        {
            if (_mode != DiffViewMode.SideBySide)
            {
                return _textLeft;
            }

            return side == 1 && !IsFullWidthRow(row) ? Math.Floor(Bounds.Width / 2.0) + _sideTextLeft : _sideTextLeft;
        }

        private string? TextAt(int row, int side, bool forCopy = false)
        {
            DiffLine? line;
            if (_mode == DiffViewMode.SideBySide)
            {
                if (row < 0 || row >= _rows.Count)
                {
                    return null;
                }

                var pair = _rows[row];
                line = IsFullWidthRow(row) || side == 0 ? pair.Left : pair.Right;
            }
            else
            {
                line = row >= 0 && row < _lines.Count ? _lines[row] : null;
            }

            if (line is null
                || line.Kind == DiffLineKind.Message
                || (forCopy && line.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader))
            {
                return null;
            }

            return line.Text;
        }

        private void DrawTextSelection(DrawingContext context, int row, int side, double textLeft, double y)
        {
            if (_selectsLines
                || (side >= 0 && side != _textSelection.Side)
                || !_textSelection.Covers(row))
            {
                return;
            }

            if (TextAt(row, side < 0 ? 0 : side) is not { } text
                || _textSelection.RowRange(row, DiffTextSelection.ContentLength(text)) is not { } range)
            {
                return;
            }

            var charWidth = CharWidth;
            var startColumn = DiffTextSelection.DisplayColumn(text, range.Start);
            var endColumn = DiffTextSelection.DisplayColumn(text, range.End);
            var lineBreak = _textSelection.ContinuesAfter(row) ? charWidth : 0;
            var width = ((endColumn - startColumn) * charWidth) + lineBreak;
            if (width <= 0)
            {
                return;
            }

            context.DrawRectangle(_selectionBackground, null, new Rect(textLeft + (startColumn * charWidth), y, width, _rowHeight));
        }

        private int RowCount() => _mode == DiffViewMode.SideBySide ? _rows.Count : _lines.Count;

        private int DragTargetIndex(double y)
        {
            var count = RowCount();
            if (count == 0)
            {
                return -1;
            }

            var viewport = ViewportHeight();
            if (_scrollViewer is not null && viewport > 0)
            {
                var offset = _scrollViewer.Offset.Y;
                if (y < offset)
                {
                    ScrollBy(-_rowHeight);
                    return Math.Clamp((int)Math.Floor(_scrollViewer.Offset.Y / _rowHeight), 0, count - 1);
                }

                if (y >= offset + viewport)
                {
                    ScrollBy(_rowHeight);
                    return Math.Clamp(
                        (int)Math.Ceiling((_scrollViewer.Offset.Y + viewport) / _rowHeight) - 1,
                        0,
                        count - 1);
                }
            }

            return Math.Clamp((int)Math.Floor(y / _rowHeight), 0, count - 1);
        }

        private void ScrollBy(double delta)
        {
            if (_scrollViewer is null)
            {
                return;
            }

            var offset = _scrollViewer.Offset;
            var max = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
            _scrollViewer.Offset = new Vector(offset.X, Math.Clamp(offset.Y + delta, 0, max));
        }

        private void NotifySelectionChanged()
        {
            var indexes = _selection.Indexes;
            if (_selectedIndexes.SequenceEqual(indexes))
            {
                return;
            }

            _selectedIndexes = indexes;
            InvalidateVisual();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private async Task CopyToClipboardAsync(string text)
        {
            if (text.Length == 0 || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            {
                return;
            }

            try
            {
                await clipboard.SetTextAsync(text);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or System.Runtime.InteropServices.COMException)
            {
            }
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
            var borderBrush = _borderBrush;

            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var viewportHeight = ViewportHeight();
            var first = Math.Max(0, (int)Math.Floor(offsetY / _rowHeight));
            var last = Math.Min(_rows.Count - 1, (int)Math.Ceiling((offsetY + viewportHeight) / _rowHeight));
            var width = Bounds.Width;
            var columnWidth = Math.Floor(width / 2.0);
            var rightWidth = Math.Max(0, width - columnWidth);
            var leftTextLeft = _sideTextLeft;
            var rightTextLeft = columnWidth + _sideTextLeft;
            ShowSyntax(_rowHeaders, first, last);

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
                            ClearSideCache();
                        }

                        var isFileHeader = row.Left.Kind == DiffLineKind.FileHeader;
                        headerTexts = new CachedSideBySideTexts(
                            null,
                            CreateText(row.Left.Text, isFileHeader ? foreground : muted, isFileHeader),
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
                    var headerTextY = y + ((_rowHeight - _textHeight) / 2);
                    using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, width - leftTextLeft), _rowHeight)))
                    {
                        DrawTextSelection(context, i, -1, leftTextLeft, y);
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

                var textY = y + ((_rowHeight - _textHeight) / 2);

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
                    using (context.PushClip(new Rect(leftTextLeft, y, Math.Max(0, columnWidth - leftTextLeft), _rowHeight)))
                    {
                        DrawMarks(context, texts.LeftMarks, row.Left!.Kind, leftTextLeft, y);
                        DrawTextSelection(context, i, 0, leftTextLeft, y);
                        DrawBody(context, texts.LeftBody, texts.LeftColored, new Point(leftTextLeft, textY));
                    }
                }

                if (texts.RightNumber is not null)
                {
                    context.DrawText(texts.RightNumber, new Point(columnWidth + _gutterWidth - NumberPadding - texts.RightNumber.Width, textY));
                }

                if (texts.RightBody is not null)
                {
                    using (context.PushClip(new Rect(rightTextLeft, y, Math.Max(0, width - rightTextLeft), _rowHeight)))
                    {
                        DrawMarks(context, texts.RightMarks, row.Right!.Kind, rightTextLeft, y);
                        DrawTextSelection(context, i, 1, rightTextLeft, y);
                        DrawBody(context, texts.RightBody, texts.RightColored, new Point(rightTextLeft, textY));
                    }
                }
            }

            if (columnWidth > 0 && columnWidth < width)
            {
                context.DrawRectangle(borderBrush, null, new Rect(columnWidth, 0, 1, Bounds.Height));
            }
        }

        private void DrawMarks(DrawingContext context, Rect[]? marks, DiffLineKind kind, double textLeft, double y)
        {
            if (marks is null)
            {
                return;
            }

            var brush = kind == DiffLineKind.Removed ? _removedWordBackground : _addedWordBackground;
            foreach (var mark in marks)
            {
                context.DrawRectangle(brush, null, new Rect(textLeft + mark.X, y, mark.Width, _rowHeight));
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
            ClearTextCaches();
            _foreground = FindBrush("WpTextBrush", Brushes.Black);
            _muted = FindBrush("WpMutedBrush", Brushes.Gray);
            _addedBackground = FindBrush("WpAddBgBrush", Brushes.Transparent);
            _removedBackground = FindBrush("WpDelBgBrush", Brushes.Transparent);
            _addedWordBackground = FindBrush("WpAddWordBgBrush", Brushes.Transparent);
            _removedWordBackground = FindBrush("WpDelWordBgBrush", Brushes.Transparent);
            _hunkBackground = FindBrush("WpHunkBrush", Brushes.Transparent);
            _selectionBackground = FindBrush("WpSelectionBrush", Brushes.Transparent);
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
            InvalidateVisual();
        }

        private void ClearTextCaches()
        {
            ClearInlineCache();
            ClearSideCache();
            _syntaxStyles.Clear();
            ColoredTextCount = 0;
        }

        private void ClearInlineCache()
        {
            foreach (var texts in _textCache.Values)
            {
                texts.Colored?.Dispose();
            }

            _textCache.Clear();
        }

        private void ClearSideCache()
        {
            foreach (var texts in _sideCache.Values)
            {
                texts.LeftColored?.Dispose();
                texts.RightColored?.Dispose();
            }

            _sideCache.Clear();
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

        // FormattedText shapes its runs again on each draw. A TextLayout keeps them, and a colored row
        // has many runs.
        // A row with marks has a layout too: the marks come from the positions of its glyphs.
        private TextLayout? CreateColored(
            DiffLine line,
            int file,
            bool oldSide,
            IReadOnlyList<TextRange>? parts,
            out Rect[]? marks)
        {
            marks = null;
            if (line.Kind is not (DiffLineKind.Context or DiffLineKind.Added or DiffLineKind.Removed))
            {
                return null;
            }

            var marked = parts is { Count: > 0 } ? DrawnRanges(line.Text, parts) : [];
            var styles = SyntaxStyles(line, file, oldSide, marked);
            if (styles is null && marked.Count == 0)
            {
                return null;
            }

            var layout = new TextLayout(DrawnText(line.Text), _typeface, _fontSize, _foreground, textStyleOverrides: styles);
            if (styles is not null)
            {
                ColoredTextCount++;
            }

            if (marked.Count > 0)
            {
                marks = MarkGeometry.Of(layout.TextLines[0], marked);
            }

            return layout;
        }

        // The parts of the line as ranges of the drawn text.
        private static List<TextRange> DrawnRanges(string text, IReadOnlyList<TextRange> parts)
        {
            var ranges = new List<TextRange>(parts.Count);
            var source = 0;
            var drawn = 0;
            foreach (var part in parts)
            {
                var start = DiffTextSelection.DrawnLength(text, source, part.Start, drawn);
                source = part.Start + part.Length;
                drawn = DiffTextSelection.DrawnLength(text, part.Start, source, start);
                if (drawn > start)
                {
                    ranges.Add(new TextRange(start, drawn - start));
                }
            }

            return ranges;
        }

        private List<ValueSpan<TextRunProperties>>? SyntaxStyles(
            DiffLine line,
            int file,
            bool oldSide,
            IReadOnlyList<TextRange> marked)
        {
            if (_syntax?.ColorsOf(file) is not { } colors
                || (oldSide ? colors.Old : colors.New) is not { } side
                || (oldSide ? line.OldNo : line.NewNo) is not { } number)
            {
                return null;
            }

            var palette = side.Palette(_syntax.Theme(_cachedDarkTheme == true));
            var source = 0;
            var drawn = 0;
            List<ValueSpan<TextRunProperties>>? styles = null;
            foreach (var span in side.SpansFor(number, line.Text))
            {
                if (palette[span.ScopeId] is not { } color)
                {
                    continue;
                }

                var start = DiffTextSelection.DrawnLength(line.Text, source, span.Start, drawn);
                source = span.Start + span.Length;
                drawn = DiffTextSelection.DrawnLength(line.Text, span.Start, source, start);
                if (drawn > start)
                {
                    foreach (var (piece, onMark) in DiffWordMarks.Split(new TextRange(start, drawn - start), marked))
                    {
                        var style = SyntaxStyle(color, onMark);
                        (styles ??= []).Add(new ValueSpan<TextRunProperties>(piece.Start, piece.Length, style));
                    }
                }
            }

            return styles;
        }

        private TextRunProperties SyntaxStyle(SyntaxColor color, bool onMark)
        {
            if (!_syntaxStyles.TryGetValue((color, onMark), out var cached))
            {
                var backgrounds = onMark ? _wordBackgrounds : _syntaxBackgrounds;
                var readable = SyntaxContrast.Readable(color, _cachedDarkTheme == true, backgrounds);
                var brush = new ImmutableSolidColorBrush(Color.FromRgb(readable.R, readable.G, readable.B));
                cached = (
                    new SyntaxColor(readable.R, readable.G, readable.B),
                    new GenericTextRunProperties(_typeface, _fontSize, foregroundBrush: brush));
                _syntaxStyles.Add((color, onMark), cached);
            }

            return cached.Style;
        }

        private static void DrawBody(DrawingContext context, FormattedText plain, TextLayout? colored, Point origin)
        {
            if (colored is null)
            {
                context.DrawText(plain, origin);
            }
            else
            {
                colored.Draw(context, origin);
            }
        }

        private FormattedText? CreateMarker(DiffLineKind kind) => kind switch
        {
            DiffLineKind.Added => CreateText("+", _addedMarker, bold: true),
            DiffLineKind.Removed => CreateText("-", _removedMarker, bold: true),
            _ => null,
        };

        private FormattedText CreateText(string text, IBrush foreground, bool bold = false)
        {
            return new FormattedText(
                DrawnText(text),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                bold ? _boldTypeface : _typeface,
                _fontSize,
                foreground);
        }

        private static string DrawnText(string text) =>
            DiffTextSelection.ExpandTabs(text.Contains('\r') ? text.Replace("\r", string.Empty) : text);

        private IBrush FindBrush(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
                ? brush
                : fallback;

        private readonly record struct CachedLineTexts(
            FormattedText? OldLine,
            FormattedText? NewLine,
            FormattedText Body,
            FormattedText? Marker,
            TextLayout? Colored,
            Rect[]? Marks);

        private readonly record struct CachedSideBySideTexts(
            FormattedText? LeftNumber,
            FormattedText? LeftBody,
            FormattedText? RightNumber,
            FormattedText? RightBody,
            FormattedText? LeftMarker,
            FormattedText? RightMarker,
            TextLayout? LeftColored,
            TextLayout? RightColored,
            Rect[]? LeftMarks,
            Rect[]? RightMarks);

        private readonly record struct HunkHitTarget(Rect Rect, HunkItem Hunk, bool IsDiscard);
    }
}
