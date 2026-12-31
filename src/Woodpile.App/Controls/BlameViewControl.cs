using System.Globalization;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Utilities;
using Woodpile.App.Highlighting;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

/// <summary>
/// Shows the text of a file with the blame answer next to each line. It draws only the visible lines.
/// Use <see cref="Control.ContextFlyout"/> for the context menu: a right click moves <see cref="CurrentLine"/> first.
/// </summary>
public sealed partial class BlameViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<string>?> LinesProperty =
        AvaloniaProperty.Register<BlameViewControl, IReadOnlyList<string>?>(nameof(Lines));

    public static readonly StyledProperty<BlameModel?> ModelProperty =
        AvaloniaProperty.Register<BlameViewControl, BlameModel?>(nameof(Model));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<BlameViewControl, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<BlameViewControl, double>(nameof(DiffFontSize), MonoTextMetrics.DefaultFontSize);

    /// <summary>False hides the age strip, the author column and every action of that column.</summary>
    public static readonly StyledProperty<bool> ShowAuthorColumnProperty =
        AvaloniaProperty.Register<BlameViewControl, bool>(nameof(ShowAuthorColumn), true);

    /// <summary>The syntax colors of Contents. Null keeps plain text; the author column ignores them.</summary>
    public static readonly StyledProperty<FileSyntax?> SyntaxProperty =
        AvaloniaProperty.Register<BlameViewControl, FileSyntax?>(nameof(Syntax));

    /// <summary>The selected line, 1-based as in the number column. 0 means no line.</summary>
    public static readonly StyledProperty<int> CurrentLineProperty =
        AvaloniaProperty.Register<BlameViewControl, int>(nameof(CurrentLine), 0, defaultBindingMode: BindingMode.TwoWay);

    public static readonly DirectProperty<BlameViewControl, bool> IsMeasuringWidthProperty =
        AvaloniaProperty.RegisterDirect<BlameViewControl, bool>(nameof(IsMeasuringWidth), control => control.IsMeasuringWidth);

    public static readonly DirectProperty<BlameViewControl, bool> HasLayoutErrorProperty =
        AvaloniaProperty.RegisterDirect<BlameViewControl, bool>(nameof(HasLayoutError), control => control.HasLayoutError);

    private readonly BlameCanvas _canvas;
    private readonly ScrollViewer _scrollViewer;
    private bool _suspended;
    private bool _isMeasuringWidth;
    private bool _hasLayoutError;

    public BlameViewControl()
    {
        Focusable = true;
        _canvas = new BlameCanvas(
            () => Focus(),
            () => IsFocused,
            value => SetAndRaise(IsMeasuringWidthProperty, ref _isMeasuringWidth, value),
            value => SetAndRaise(HasLayoutErrorProperty, ref _hasLayoutError, value));
        _canvas.CurrentLineChanged += (_, line) =>
        {
            if (!_suspended)
            {
                SetCurrentValue(CurrentLineProperty, line + 1);
            }
        };
        _canvas.CommitActivated += (_, commit) => CommitActivated?.Invoke(this, commit);

        _scrollViewer = new ScrollViewer
        {
            Content = _canvas,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
        };
        _canvas.Attach(_scrollViewer);
        Child = new Grid { Children = { _scrollViewer, _canvas.ToolTipPopup } };
    }

    public IReadOnlyList<string>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public BlameModel? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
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

    public bool ShowAuthorColumn
    {
        get => GetValue(ShowAuthorColumnProperty);
        set => SetValue(ShowAuthorColumnProperty, value);
    }

    public FileSyntax? Syntax
    {
        get => GetValue(SyntaxProperty);
        set => SetValue(SyntaxProperty, value);
    }

    public int CurrentLine
    {
        get => GetValue(CurrentLineProperty);
        set => SetValue(CurrentLineProperty, value);
    }

    public BlameCommit? CurrentCommit => _canvas.CurrentCommit;

    public bool IsMeasuringWidth => _isMeasuringWidth;

    public bool HasLayoutError => _hasLayoutError;

    public string LayoutErrorText =>
        $"Could not display the file; width is incomplete. Select a line and press {Shortcuts.Modifier}+C to copy it.";

    /// <summary>Gives the full commit message for the tooltip. Return null to show the summary.</summary>
    public Func<BlameCommit, string?>? MessageProvider
    {
        get => _canvas.MessageProvider;
        set => _canvas.MessageProvider = value;
    }

    /// <summary>Raised on a double click in the author column and on Enter. The argument is the commit of the current line.</summary>
    public event EventHandler<BlameCommit>? CommitActivated;

    /// <summary>Builds an open tooltip again, for example when the full commit message has arrived.</summary>
    public void RefreshToolTip() => _canvas.RefreshToolTip();

    /// <summary>Drops the shown text and every cache, for example when the view model is removed.</summary>
    public void Clear()
    {
        _canvas.Clear();
        MessageProvider = null;
    }

    /// <summary>Selects the line (1-based) and scrolls so that it is visible.</summary>
    public void ScrollToLine(int line)
    {
        CurrentLine = line;
        _canvas.RevealCurrent();
    }

    /// <summary>Selects the line (1-based) and brings the character range into the visible column.</summary>
    public void ScrollToMatch(int line, int characterIndex, int length)
    {
        CurrentLine = line;
        _canvas.PlaceCaret(line - 1, characterIndex);
        _canvas.RevealCurrent();
        _canvas.RevealColumn(line - 1, characterIndex, length);
    }

    internal double HorizontalOffset => _scrollViewer.Offset.X;

    internal double HorizontalExtent => _scrollViewer.Extent.Width;

    internal double HorizontalViewport => _scrollViewer.Viewport.Width;

    internal double GutterWidth => _canvas.GutterWidth;

    internal double CharWidth => _canvas.CharWidth;

    internal ScrollViewer ScrollViewerForTests => _scrollViewer;

    internal bool IsCharacterVisible(int line, int characterIndex) =>
        _canvas.IsCharacterVisible(line - 1, characterIndex);

    internal double LineTextWidthForTests(int line) => _canvas.LineTextWidth(line - 1);

    internal bool LineUsesPixelLayoutForTests(int line) => _canvas.LineUsesPixelLayout(line - 1);

    internal int LineChunkCountForTests(int line) => _canvas.LineChunkCount(line - 1);

    internal int CachedChunkLayoutsForTests => _canvas.CachedChunkLayouts;

    internal int CachedContentSlicesForTests => _canvas.CachedContentSlices;

    internal int CachedMeasurerRunsForTests => _canvas.CachedMeasurerRuns;

    internal string? LineDisplayForTests(int line) => _canvas.LineDisplay(line - 1);

    internal int MeasuredLineCountForTests => _canvas.MeasuredLineCount;

    internal double MeasuredMaxWidthForTests => _canvas.MeasuredMaxWidth;

    internal int CachedContentLinesForTests => _canvas.CachedContentLines;

    internal bool IsLineMeasuredForTests(int line) => _canvas.IsLineMeasured(line - 1);

    internal int ColoredTextCount => _canvas.ColoredTextCount;

    internal IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _canvas.DrawnSyntaxColors;

    internal int CachedColoredLayoutsForTests => _canvas.CachedColoredLayouts;

    internal void MeasureBatchForTests(int count) => _canvas.MeasureBatch(count, false);

    internal Action<string, string>? LayoutProbeForTests
    {
        get => _canvas.LayoutProbeForTests;
        set => _canvas.LayoutProbeForTests = value;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LinesProperty)
        {
            _canvas.Lines = Lines ?? [];
        }
        else if (change.Property == ModelProperty)
        {
            _canvas.Model = Model;
        }
        else if (change.Property == CurrentLineProperty)
        {
            _canvas.SetCurrentLine(CurrentLine - 1);
        }
        else if (change.Property == DiffTypefaceProperty || change.Property == DiffFontSizeProperty)
        {
            _canvas.SetFont(DiffTypeface, DiffFontSize);
        }
        else if (change.Property == ShowAuthorColumnProperty)
        {
            _scrollViewer.HorizontalScrollBarVisibility =
                ShowAuthorColumn ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            _canvas.SetShowAuthorColumn(ShowAuthorColumn);
        }
        else if (change.Property == SyntaxProperty)
        {
            _canvas.Syntax = Syntax;
        }
        else if (change.Property == IsFocusedProperty)
        {
            _canvas.InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && _canvas.HandleKey(e))
        {
            e.Handled = true;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _suspended = true;
        _canvas.Clear();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_suspended)
        {
            _canvas.Lines = Lines ?? [];
            _canvas.Model = Model;
            _canvas.SetCurrentLine(CurrentLine - 1);
            _suspended = false;
        }
    }

    private sealed partial class BlameCanvas : Control
    {
        private const int MaxCachedLines = 1024;
        private const int MaxCachedChunks = 512;
        private const double ToolTipMaxWidth = 480;
        private const double NumberPadding = MonoTextMetrics.NumberPadding;
        private static readonly TimeSpan ToolTipDelay = TimeSpan.FromMilliseconds(450);

        private readonly Action _requestFocus;
        private readonly Action<bool> _setMeasuring;
        private readonly Action<bool> _setLayoutError;
        private readonly Dictionary<int, LineTexts> _lineCache = new();
        private readonly Dictionary<int, FormattedText> _numberCache = new();
        private readonly Dictionary<SliceKey, ContentSlice> _contentCache = new();
        private readonly Dictionary<ChunkKey, TextLayout> _chunkCache = new();
        private readonly Dictionary<SliceKey, ColoredSlice> _coloredSliceCache = new();
        private readonly Dictionary<ChunkKey, TextLayout> _coloredChunkCache = new();
        private readonly Dictionary<int, SyntaxSpan[]> _lineSpans = new();
        private readonly Dictionary<SyntaxColor, SyntaxRunStyle> _syntaxStyles = new();
        private IReadOnlyList<Rgb> _syntaxBackgrounds = [];
        private FileSyntax? _syntax;
        private FileSyntax? _paletteSyntax;
        private bool _paletteDark;
        private SyntaxColor?[]? _palette;
        private readonly Dictionary<int, AuthorTexts> _authorCache = new();
        private readonly IBrush[] _ageBrushes = new IBrush[BlameAge.BucketCount];
        private readonly DispatcherTimer _toolTipTimer = new() { Interval = ToolTipDelay };
        private IReadOnlyList<string> _lines = [];
        private readonly Dictionary<int, ContentsLine> _contents = new();
        private double[]? _lineWidths;
        private int _measurementVersion;
        private int _measurementIndex;
        private int _measuredLineCount;
        private bool _widthUpdateQueued;
        private bool _layoutFailed;
        private ContentsTextMeasurer? _measurer;
        private bool _isMonospace;
        private BlameModel? _model;
        private ScrollViewer? _scrollViewer;
        private bool? _cachedDarkTheme;
        private bool _showAuthorColumn = true;
        private double _charWidth = 8.0;
        private double _maxLineWidth;
        private IBrush _foreground = Brushes.Black;
        private IBrush _muted = Brushes.Gray;
        private IBrush _border = Brushes.Gray;
        private IBrush _hover = Brushes.Transparent;
        private IBrush _currentNumber = Brushes.Transparent;
        private IBrush _pending = Brushes.Transparent;
        private IBrush _accent = Brushes.Gray;
        private Typeface _typeface = new(FontSafety.DefaultDiffFamily);
        private double _fontSize = MonoTextMetrics.DefaultFontSize;
        private double _rowHeight = MonoTextMetrics.RowHeight(MonoTextMetrics.DefaultFontSize);
        private double _textHeight = 18.0;
        private double _gutterWidth = MonoTextMetrics.GutterWidth(MonoTextMetrics.DefaultFontSize);
        private BlameColumns _columns;
        private DateTimeOffset _now = DateTimeOffset.Now;
        private int _current = -1;
        private int _hoverLine = -1;
        private int _toolTipLine = -1;

        public BlameCanvas(Action requestFocus, Func<bool> isFocused, Action<bool> setMeasuring, Action<bool> setLayoutError)
        {
            _requestFocus = requestFocus;
            _isFocused = isFocused;
            _scrollTimer.OnTick(AutoScroll);
            _setMeasuring = setMeasuring;
            _setLayoutError = setLayoutError;
            ToolTipPopup = new Popup
            {
                Placement = PlacementMode.Right,
                PlacementTarget = this,
                IsLightDismissEnabled = false,
                HorizontalOffset = 8,
            };
            _toolTipTimer.OnTick(ShowToolTip);
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += (_, e) => EndDrag(e.Pointer);
            PointerCaptureLost += (_, _) => EndDrag(null);
            PointerExited += (_, _) => SetHover(-1);
            SetFont(null, MonoTextMetrics.DefaultFontSize);
        }

        public event EventHandler<int>? CurrentLineChanged;

        public event EventHandler<BlameCommit>? CommitActivated;

        public Popup ToolTipPopup { get; }

        public Func<BlameCommit, string?>? MessageProvider { get; set; }

        internal Action<string, string>? LayoutProbeForTests { get; set; }

        public BlameCommit? CurrentCommit =>
            _model is { } model && _current >= 0 && _current < model.LineCount ? model.CommitAt(_current) : null;

        internal double GutterWidth => _gutterWidth;

        internal double CharWidth => _charWidth;

        public IReadOnlyList<string> Lines
        {
            set
            {
                _lines = value;
                ResetSelection();
                ClearContentCaches();
                _lineCache.Clear();
                _authorCache.Clear();
                _numberCache.Clear();
                HideToolTip();
                UpdateLineMetrics();
                if (!_showAuthorColumn && _scrollViewer is not null && _scrollViewer.Offset.X != 0)
                {
                    _scrollViewer.Offset = new Vector(0, _scrollViewer.Offset.Y);
                }

                if (_current >= _lines.Count)
                {
                    SetCurrentLine(-1);
                }

                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public FileSyntax? Syntax
        {
            set
            {
                if (ReferenceEquals(_syntax, value))
                {
                    return;
                }

                _syntax = value;
                ClearColoredTextCaches();
                InvalidateVisual();
            }
        }

        public int ColoredTextCount { get; private set; }

        public IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors =>
            _syntaxStyles.Values.Select(style => style.Drawn).Distinct().ToArray();

        public int CachedColoredLayouts => _coloredSliceCache.Count + _coloredChunkCache.Count;

        public BlameModel? Model
        {
            set
            {
                if (_model is not null)
                {
                    _model.Changed -= OnModelChanged;
                }

                _model = value;
                if (_model is not null)
                {
                    _model.Changed += OnModelChanged;
                }
                else
                {
                    HideToolTip();
                }

                OnModelChanged(this, EventArgs.Empty);
            }
        }

        public void SetShowAuthorColumn(bool show)
        {
            if (_showAuthorColumn == show)
            {
                return;
            }

            _showAuthorColumn = show;
            if (!show)
            {
                HideToolTip();
                SetHover(-1);
            }

            _lineCache.Clear();
            _authorCache.Clear();
            _numberCache.Clear();
            ClearContentCaches();
            UpdateLineMetrics();
            if (show && _scrollViewer is not null && _scrollViewer.Offset.X != 0)
            {
                _scrollViewer.Offset = new Vector(0, _scrollViewer.Offset.Y);
            }

            InvalidateMeasure();
            InvalidateVisual();
        }

        public void Clear()
        {
            Lines = [];
            Model = null;
            SetCurrentLine(-1);
            _hoverLine = -1;
            _toolTipLine = -1;
            HideToolTip();
            ToolTipPopup.Child = null;
            _measurer?.Clear();
            _measurer = null;
        }

        public void SetFont(Typeface? typeface, double fontSize)
        {
            _fontSize = MonoTextMetrics.ClampFontSize(fontSize);
            _typeface = FontSafety.EnsureTypeface(typeface, FontSafety.DefaultDiffFamily);
            _rowHeight = MonoTextMetrics.RowHeight(_fontSize);
            _charWidth = new FormattedText(
                new string('0', 32),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _typeface,
                _fontSize,
                Brushes.Black).Width / 32;
            var probe = CreateText("Ag", Brushes.Black);
            _textHeight = probe.Height;
            _isMonospace = IsMonospace(_typeface, _fontSize, _charWidth);
            _lineCache.Clear();
            _authorCache.Clear();
            _numberCache.Clear();
            ClearContentCaches();
            _measurer = null;
            UpdateLineMetrics();
            InvalidateMeasure();
            InvalidateVisual();
        }

        public void Attach(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
            scrollViewer.ScrollChanged += (_, _) => OnScrolled();
            scrollViewer.SizeChanged += (_, _) =>
            {
                HideToolTip();
                InvalidateMeasure();
                InvalidateVisual();
            };
        }

        private void OnScrolled()
        {
            HideToolTip();
            InvalidateVisual();
        }

        private void UpdateLineMetrics()
        {
            _gutterWidth = MonoTextMetrics.LineNumberGutterWidth(_fontSize, _charWidth, _lines.Count);
            if (_showAuthorColumn)
            {
                _lineWidths = null;
                _maxLineWidth = 0;
                _columns = BlameColumns.Create(_charWidth, _gutterWidth, true);
                return;
            }

            if (_lines.Count == 0)
            {
                _lineWidths = null;
                _maxLineWidth = 0;
                _columns = BlameColumns.Create(_charWidth, _gutterWidth, false);
                return;
            }

            _lineWidths = new double[_lines.Count];
            Array.Fill(_lineWidths, -1);
            _measurementIndex = 0;
            _measuredLineCount = 0;
            _maxLineWidth = 0;
            _columns = BlameColumns.Create(_charWidth, _gutterWidth, false);
            _setMeasuring(true);
            ScheduleMeasurement(_measurementVersion);
        }

        private ContentsLine CreateContentLine(int lineIndex)
        {
            var line = _lines[lineIndex];
            LayoutProbeForTests?.Invoke("measure", line);
            if (_isMonospace && MonoTextLine.CanUseAsciiCells(line))
            {
                return ContentsLine.FromCell(MonoTextLine.Analyze(line));
            }

            _measurer ??= new ContentsTextMeasurer(_typeface, _fontSize);
            var display = IsTooLongPlaceholder(lineIndex)
                ? $"Line too long to display accurately. Select the line and press {Shortcuts.Modifier}+C to copy it."
                : line;
            return ContentsLine.FromPixel(new ContentsLineLayout(display, _measurer));
        }

        private bool IsTooLongPlaceholder(int lineIndex)
        {
            if (lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return false;
            }

            var line = _lines[lineIndex];
            return line.Length > ContentsLineLayout.MaxLineChars &&
                !(_isMonospace && MonoTextLine.CanUseAsciiCells(line));
        }

        private ContentsLine GetContentLine(int lineIndex)
        {
            if (!_contents.TryGetValue(lineIndex, out var content))
            {
                content = CreateContentLine(lineIndex);
                if (_contents.Count >= MaxCachedChunks)
                {
                    _contents.Clear();
                }

                _contents.Add(lineIndex, content);
            }

            RecordWidth(lineIndex, content);
            return content;
        }

        private void RecordWidth(int lineIndex, ContentsLine content)
        {
            if (_lineWidths is not { } widths || widths[lineIndex] >= 0)
            {
                return;
            }

            var width = content.Cell is { } cell ? cell.Cells * _charWidth : content.Pixel?.Width ?? 0;
            widths[lineIndex] = width;
            _measuredLineCount++;
            if (width > _maxLineWidth)
            {
                _maxLineWidth = width;
            }

            if (!_widthUpdateQueued)
            {
                _widthUpdateQueued = true;
                var version = _measurementVersion;
                Dispatcher.UIThread.Post(() =>
                {
                    if (version == _measurementVersion && _lineWidths is { } current)
                    {
                        _widthUpdateQueued = false;
                        _setMeasuring(_measuredLineCount < current.Length);
                        InvalidateMeasure();
                    }
                }, DispatcherPriority.Loaded);
            }
        }

        private void ScheduleMeasurement(int version) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (version == _measurementVersion && _lineWidths is not null)
                {
                    MeasureBatch(32, true);
                }
            }, DispatcherPriority.Background);

        internal void MeasureBatch(int maxLines, bool reschedule)
        {
            if (_layoutFailed || _lineWidths is not { } widths)
            {
                return;
            }

            var start = Stopwatch.GetTimestamp();
            var count = 0;
            while (_measurementIndex < widths.Length && count < maxLines)
            {
                var index = _measurementIndex++;
                if (widths[index] < 0)
                {
                    try
                    {
                        RecordWidth(index, CreateContentLine(index));
                    }
                    catch (Exception exception) when (IsRecoverableLayoutError(exception))
                    {
                        FailLayout(exception);
                        return;
                    }

                    count++;
                }

                if (reschedule && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 4)
                {
                    break;
                }
            }

            if (reschedule && _measuredLineCount < widths.Length)
            {
                ScheduleMeasurement(_measurementVersion);
            }
        }

        public void SetCurrentLine(int line)
        {
            line = line >= 0 && line < _lines.Count ? line : -1;
            if (_current == line)
            {
                return;
            }

            _current = line;
            if (_selection.HasAnchor && _selection.Caret.Row != line)
            {
                _selection.Clear();
            }

            InvalidateVisual();
            CurrentLineChanged?.Invoke(this, line);
        }

        public void RevealCurrent()
        {
            if (_scrollViewer is null || _current < 0)
            {
                return;
            }

            var offset = _scrollViewer.Offset;
            var target = BlameLayout.OffsetToReveal(_current, _rowHeight, offset.Y, ViewportHeight());
            if (target != offset.Y)
            {
                _scrollViewer.Offset = new Vector(offset.X, target);
            }
        }

        public void RevealColumn(int lineIndex, int characterIndex, int length)
        {
            if (_showAuthorColumn || _scrollViewer is null || lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return;
            }

            if (IsTooLongPlaceholder(lineIndex))
            {
                if (_scrollViewer.Offset.X != 0)
                {
                    _scrollViewer.Offset = new Vector(0, _scrollViewer.Offset.Y);
                }

                return;
            }

            GetContentRange(lineIndex, characterIndex, length, out var matchStart, out var matchEnd);
            if (_layoutFailed)
            {
                return;
            }

            InvalidateMeasure();
            _scrollViewer.UpdateLayout();
            if (matchEnd <= matchStart)
            {
                matchEnd = matchStart + _charWidth;
            }

            var textWidth = ViewportWidth() - UiTokens.Thickness("WpScrollBarGutter").Right - _columns.TextLeft;
            if (textWidth <= 0)
            {
                return;
            }

            var maxOffset = Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width);
            var offset = _scrollViewer.Offset.X;
            var margin = Math.Min(_charWidth * 2, textWidth / 4);
            if (matchStart < offset + margin || matchEnd > offset + textWidth - margin)
            {
                offset = Math.Max(0, matchStart - margin);
            }

            offset = Math.Clamp(offset, 0, maxOffset);
            if (Math.Abs(offset - _scrollViewer.Offset.X) > 0.5)
            {
                _scrollViewer.Offset = new Vector(offset, _scrollViewer.Offset.Y);
            }
        }

        public bool IsCharacterVisible(int lineIndex, int characterIndex)
        {
            if (_showAuthorColumn || _layoutFailed || _scrollViewer is null || lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return false;
            }

            if (IsTooLongPlaceholder(lineIndex))
            {
                return _scrollViewer.Offset.X == 0;
            }

            GetContentRange(lineIndex, characterIndex, 1, out var startPixel, out _);
            if (_layoutFailed)
            {
                return false;
            }

            var screenX = _columns.TextLeft + startPixel - _scrollViewer.Offset.X;
            var textRight = ViewportWidth() - UiTokens.Thickness("WpScrollBarGutter").Right;
            return screenX >= _columns.TextLeft - 0.5 && screenX < textRight;
        }

        internal double LineTextWidth(int lineIndex)
        {
            if (_showAuthorColumn || _lineWidths is null || lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return 0;
            }

            var content = GetContentLine(lineIndex);
            return content.Cell is { } cell ? cell.Cells * _charWidth : content.Pixel?.Width ?? 0;
        }

        internal int CachedChunkLayouts => _chunkCache.Count;

        internal int CachedContentSlices => _contentCache.Count;

        internal int CachedMeasurerRuns => _measurer?.CachedRuns ?? 0;

        internal int MeasuredLineCount => _measuredLineCount;

        internal double MeasuredMaxWidth => _maxLineWidth;

        internal int CachedContentLines => _contents.Count;

        internal bool IsLineMeasured(int lineIndex) =>
            _lineWidths is { } widths && lineIndex >= 0 && lineIndex < widths.Length && widths[lineIndex] >= 0;

        internal string? LineDisplay(int lineIndex) =>
            _lineWidths is not null && lineIndex >= 0 && lineIndex < _lines.Count &&
            GetContentLine(lineIndex).Pixel is { ChunkCount: > 0 } pixel
                ? pixel.BuildChunkDisplay(0, out _, out _)
                : null;

        internal bool LineUsesPixelLayout(int lineIndex) =>
            !_showAuthorColumn && _lineWidths is not null && lineIndex >= 0 && lineIndex < _lines.Count &&
            GetContentLine(lineIndex).Pixel is not null;

        internal int LineChunkCount(int lineIndex)
        {
            if (_showAuthorColumn || _lineWidths is null || lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return 0;
            }

            var content = GetContentLine(lineIndex);
            return content.Cell is not null ? 1 : content.Pixel?.ChunkCount ?? 0;
        }

        private void GetContentRange(
            int lineIndex,
            int characterIndex,
            int length,
            out double startPixel,
            out double endPixel)
        {
            startPixel = 0;
            endPixel = 0;
            if (_layoutFailed || _lineWidths is null || lineIndex < 0 || lineIndex >= _lines.Count)
            {
                return;
            }

            try
            {
                LayoutProbeForTests?.Invoke("search", _lines[lineIndex]);
                var content = GetContentLine(lineIndex);
                if (content.Cell is { } cell)
                {
                    cell.CellRangeForCharacters(characterIndex, length, out var startCell, out var endCell);
                    startPixel = startCell * _charWidth;
                    endPixel = endCell * _charWidth;
                }
                else if (content.Pixel is { } pixel)
                {
                    pixel.GetRangePixels(characterIndex, length, out startPixel, out endPixel);
                }
            }
            catch (Exception exception) when (IsRecoverableLayoutError(exception))
            {
                FailLayout(exception);
            }
        }

        public bool HandleKey(KeyEventArgs e)
        {
            if (_lines.Count == 0)
            {
                return false;
            }

            if (!_showAuthorColumn)
            {
                return HandleContentsKey(e);
            }

            var group = _showAuthorColumn && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && _model is not null && _current >= 0;
            var page = BlameLayout.PageLines(ViewportHeight(), _rowHeight);
            int target;
            switch (e.Key)
            {
                case Key.Up:
                    target = group ? BlameLayout.PreviousGroupStart(_model!, _current) : _current - 1;
                    break;
                case Key.Down:
                    target = group ? BlameLayout.NextGroupStart(_model!, _current) : _current + 1;
                    break;
                case Key.PageUp:
                    target = _current - page;
                    break;
                case Key.PageDown:
                    target = _current + page;
                    break;
                case Key.Home:
                    target = 0;
                    break;
                case Key.End:
                    target = _lines.Count - 1;
                    break;
                case Key.Enter:
                    if (_showAuthorColumn && CurrentCommit is { IsUncommitted: false } commit)
                    {
                        CommitActivated?.Invoke(this, commit);
                    }

                    return true;
                default:
                    return false;
            }

            HideToolTip();
            SetCurrentLine(Math.Clamp(target, 0, _lines.Count - 1));
            RevealCurrent();
            return true;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var height = _lines.Count * _rowHeight;
            if (_showAuthorColumn)
            {
                var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
                return new Size(width, height);
            }

            var viewport = ViewportWidth();
            if (viewport <= 0 && !double.IsInfinity(availableSize.Width))
            {
                viewport = availableSize.Width;
            }

            var contentWidth = _columns.TextLeft + _maxLineWidth + UiTokens.Thickness("WpScrollBarGutter").Right;
            var desiredWidth = Math.Max(viewport, contentWidth);
            if (double.IsInfinity(desiredWidth) || desiredWidth < 0)
            {
                desiredWidth = 0;
            }

            return new Size(desiredWidth, height);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            // A transparent fill makes the canvas receive pointer events.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (_lines.Count == 0)
            {
                return;
            }

            EnsureThemeBrushes();
            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var (first, last) = BlameLayout.VisibleRange(offsetY, ViewportHeight(), _rowHeight, _lines.Count);
            var viewportWidth = _showAuthorColumn ? Bounds.Width : ViewportWidth();
            if (viewportWidth <= 0)
            {
                viewportWidth = Bounds.Width;
            }

            var offsetX = _showAuthorColumn ? 0 : _scrollViewer?.Offset.X ?? 0;
            var textRight = viewportWidth - UiTokens.Thickness("WpScrollBarGutter").Right;
            var model = _model is { } m && m.LineCount == _lines.Count ? m : null;
            var hoverGroup = model is not null ? model.GroupIndexOfLine(_hoverLine) : -1;
            var groupIndex = model?.GroupIndexOfLine(first) ?? -1;
            var dashedPen = new Pen(_muted, 2, new DashStyle([2, 2], 0));
            var framePen = new Pen(_accent, 1);

            for (var i = first; i <= last; i++)
            {
                var y = i * _rowHeight;
                var group = default(BlameGroup?);
                if (model is not null && groupIndex >= 0)
                {
                    while (groupIndex < model.Groups.Count - 1 && i >= model.Groups[groupIndex].EndLine)
                    {
                        groupIndex++;
                    }

                    group = model.Groups[groupIndex];
                }

                var commit = _showAuthorColumn && group is { IsPending: false } g ? model!.Commits[g.CommitIndex] : null;
                if (commit is not null && groupIndex == hoverGroup)
                {
                    context.DrawRectangle(_hover, null, new Rect(0, y, viewportWidth, _rowHeight));
                }

                if (i == _current)
                {
                    context.DrawRectangle(_currentNumber, null,
                        new Rect(offsetX + _columns.GutterLeft, y, _gutterWidth, _rowHeight));
                }

                if (_showAuthorColumn)
                {
                    DrawStrip(context, commit, y, dashedPen);

                    var isGroupStart = group is { } start && i == start.StartLine;
                    if (isGroupStart && groupIndex > 0)
                    {
                        context.DrawRectangle(_border, null, new Rect(0, y, _columns.AuthorWidth, 1));
                    }

                    if (isGroupStart && commit is not null)
                    {
                        DrawAuthor(context, commit, i, y);
                    }
                }

                var textY = y + ((_rowHeight - _textHeight) / 2);
                if (_showAuthorColumn)
                {
                    var texts = GetLineTexts(i);
                    context.DrawText(texts.Number, new Point(_columns.GutterRight - NumberPadding - texts.Number.Width, textY));
                    var clipWidth = Math.Max(0, textRight - _columns.TextLeft);
                    using (context.PushClip(new Rect(_columns.TextLeft, y, clipWidth, _rowHeight)))
                    {
                        context.DrawText(texts.Body, new Point(_columns.TextLeft, textY));
                    }
                }
                else
                {
                    var number = GetNumberText(i);
                    context.DrawText(number, new Point(offsetX + _columns.GutterRight - NumberPadding - number.Width, textY));
                    var available = textRight - _columns.TextLeft;
                    if (available > 0 && _lineWidths is not null && !_layoutFailed)
                    {
                        using (context.PushClip(new Rect(offsetX + _columns.TextLeft, y, available, _rowHeight)))
                        {
                            try
                            {
                                LayoutProbeForTests?.Invoke("render", _lines[i]);
                                DrawSelection(context, i, offsetX, available);
                                DrawContentLine(context, GetContentLine(i), i, offsetX, available, textY);
                                DrawCaret(context, i);
                            }
                            catch (Exception exception) when (IsRecoverableLayoutError(exception))
                            {
                                FailLayout(exception);
                            }
                        }
                    }
                }

                if (_layoutFailed && !_showAuthorColumn)
                {
                    DrawSelection(context, i, offsetX, Math.Max(0, textRight - _columns.TextLeft));
                }

                if (i == _current)
                {
                    var frameX = _showAuthorColumn ? 0.5 : offsetX + 0.5;
                    context.DrawRectangle(null, framePen, new Rect(frameX, y + 0.5, Math.Max(0, viewportWidth - 1), _rowHeight - 1));
                }
            }

            if (_showAuthorColumn)
            {
                context.DrawRectangle(_border, null, new Rect(_columns.AuthorWidth, 0, 1, Bounds.Height));
            }
        }

        private void DrawStrip(DrawingContext context, BlameCommit? commit, double y, IPen dashedPen)
        {
            var strip = new Rect(0, y, _columns.StripWidth, _rowHeight);
            if (commit is null)
            {
                context.DrawRectangle(_pending, null, strip);
            }
            else if (commit.IsUncommitted)
            {
                context.DrawLine(dashedPen, new Point(_columns.StripWidth / 2, y), new Point(_columns.StripWidth / 2, y + _rowHeight));
            }
            else
            {
                context.DrawRectangle(_ageBrushes[BlameAge.Bucket(commit.AuthorTime, _now)], null, strip);
            }
        }

        private void DrawAuthor(DrawingContext context, BlameCommit commit, int line, double y)
        {
            if (!_authorCache.TryGetValue(line, out var texts))
            {
                if (_authorCache.Count >= MaxCachedLines)
                {
                    _authorCache.Clear();
                }

                texts = commit.IsUncommitted
                    ? new AuthorTexts(CreateText("Uncommitted", _muted), null, null)
                    : new AuthorTexts(
                        CreateText(commit.ShortSha, _foreground),
                        CreateText(Truncate(commit.AuthorName, BlameColumns.NameChars), _foreground),
                        CreateText(Truncate(BlameAge.Describe(commit.AuthorTime, _now), BlameColumns.DateChars), _muted));
                _authorCache.Add(line, texts);
            }

            var textY = y + ((_rowHeight - _textHeight) / 2);
            using (context.PushClip(new Rect(_columns.StripWidth, y, _columns.AuthorWidth - _columns.StripWidth, _rowHeight)))
            {
                context.DrawText(texts.Sha, new Point(_columns.ShaX, textY));
                if (texts.Name is not null)
                {
                    context.DrawText(texts.Name, new Point(_columns.NameX, textY));
                }

                if (texts.Date is not null)
                {
                    context.DrawText(texts.Date, new Point(_columns.DateX, textY));
                }
            }
        }

        private FormattedText GetNumberText(int line)
        {
            if (_numberCache.TryGetValue(line, out var text))
            {
                return text;
            }

            if (_numberCache.Count >= MaxCachedLines)
            {
                _numberCache.Clear();
            }

            text = CreateText((line + 1).ToString(CultureInfo.InvariantCulture), _muted);
            _numberCache.Add(line, text);
            return text;
        }

        private void DrawContentLine(
            DrawingContext context,
            ContentsLine content,
            int line,
            double offsetX,
            double available,
            double textY)
        {
            if (content.Cell is { } cell)
            {
                if (cell.Cells == 0 || _charWidth <= 0)
                {
                    return;
                }

                var start = Math.Max(0, (int)Math.Floor(offsetX / _charWidth));
                var end = Math.Min(cell.Cells, (int)Math.Ceiling((offsetX + available) / _charWidth) + 1);
                if (start >= end)
                {
                    return;
                }

                if (TryDrawColoredCellSlice(context, cell, line, start, end, textY))
                {
                    return;
                }

                var key = new SliceKey(line, start, end);
                if (!_contentCache.TryGetValue(key, out var cached))
                {
                    var slice = cell.Slice(start, end, out var startCell);
                    if (slice.Length == 0)
                    {
                        return;
                    }

                    if (_contentCache.Count >= MaxCachedLines)
                    {
                        _contentCache.Clear();
                    }

                    cached = new ContentSlice(CreateText(slice, _foreground), startCell);
                    _contentCache.Add(key, cached);
                }

                context.DrawText(cached.Body, new Point(_columns.TextLeft + (cached.StartCell * _charWidth), textY));
            }
            else if (content.Pixel is { } pixel)
            {
                var right = offsetX + available;
                var chunk = pixel.FirstVisibleChunk(offsetX);
                while (chunk < pixel.ChunkCount)
                {
                    pixel.GetChunkBounds(chunk, out _, out _, out var pixelStart, out var pixelWidth);
                    if (pixelStart >= right)
                    {
                        break;
                    }

                    if (pixelWidth > 0 && pixelStart + pixelWidth > offsetX)
                    {
                        var layout = GetChunkLayout(pixel, line, chunk);
                        if (layout is not null)
                        {
                            layout.Draw(context, new Point(_columns.TextLeft + pixelStart, textY));
                        }
                    }

                    chunk++;
                }
            }
        }

        private bool TryDrawColoredCellSlice(
            DrawingContext context,
            MonoTextLine cell,
            int line,
            int start,
            int end,
            double textY)
        {
            if (_syntax is null || cell.Cells == 0 || _charWidth <= 0)
            {
                return false;
            }

            var source = _lines[line];
            if (source.Length > ContentsLineLayout.MaxLineChars)
            {
                return false;
            }

            var spans = LineSpans(line);
            if (spans.Length == 0)
            {
                return false;
            }

            var key = new SliceKey(line, start, end);
            if (_coloredSliceCache.TryGetValue(key, out var cached))
            {
                cached.Layout.Draw(context, new Point(_columns.TextLeft + (cached.StartCell * _charWidth), textY));
                return true;
            }

            var slice = cell.Slice(start, end, out var actualStart);
            if (slice.Length == 0)
            {
                return true;
            }

            var palette = CurrentPalette();
            if (palette is null)
            {
                return false;
            }

            var actualEnd = actualStart + slice.Length;
            List<ValueSpan<TextRunProperties>>? styles = null;
            foreach (var span in spans)
            {
                var spanStartChar = Math.Clamp(span.Start, 0, source.Length);
                var spanEndChar = Math.Clamp(span.Start + span.Length, 0, source.Length);
                if (spanEndChar <= spanStartChar)
                {
                    continue;
                }

                var spanStart = cell.CellForCharacter(spanStartChar);
                var spanEnd = cell.CellForCharacter(spanEndChar);
                var clippedStart = Math.Max(spanStart, actualStart);
                var clippedEnd = Math.Min(spanEnd, actualEnd);
                if (clippedEnd <= clippedStart || span.ScopeId >= palette.Length ||
                    palette[span.ScopeId] is not { } color)
                {
                    continue;
                }

                (styles ??= []).Add(new ValueSpan<TextRunProperties>(
                    clippedStart - actualStart, clippedEnd - clippedStart, SyntaxRun(color).Style));
            }

            if (styles is null)
            {
                return false;
            }

            if (_coloredSliceCache.Count >= MaxCachedLines)
            {
                ClearColoredSliceLayouts();
            }

            var layout = new TextLayout(slice, _typeface, _fontSize, _foreground, textStyleOverrides: styles);
            _coloredSliceCache.Add(key, new ColoredSlice(layout, actualStart));
            ColoredTextCount++;
            layout.Draw(context, new Point(_columns.TextLeft + (actualStart * _charWidth), textY));
            return true;
        }

        private TextLayout? GetChunkLayout(ContentsLineLayout pixel, int line, int chunk)
        {
            if (_syntax is not null && TryGetColoredChunkLayout(pixel, line, chunk) is { } colored)
            {
                return colored;
            }

            var key = new ChunkKey(line, chunk);
            if (_chunkCache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var display = pixel.BuildChunkDisplay(chunk, out _, out _);
            if (display.Length == 0)
            {
                return null;
            }

            if (_chunkCache.Count >= MaxCachedChunks)
            {
                ClearChunkLayouts();
            }

            var layout = new TextLayout(display, _typeface, _fontSize, _foreground);
            _chunkCache.Add(key, layout);
            return layout;
        }

        private TextLayout? TryGetColoredChunkLayout(ContentsLineLayout pixel, int line, int chunk)
        {
            if (_lines[line].Length > ContentsLineLayout.MaxLineChars)
            {
                return null;
            }

            var spans = LineSpans(line);
            if (spans.Length == 0)
            {
                return null;
            }

            pixel.GetChunkBounds(chunk, out var sourceStart, out var sourceEnd, out _, out _);
            var overlaps = false;
            foreach (var span in spans)
            {
                if (span.Start < sourceEnd && span.Start + span.Length > sourceStart)
                {
                    overlaps = true;
                    break;
                }
            }

            if (!overlaps)
            {
                return null;
            }

            var key = new ChunkKey(line, chunk);
            if (_coloredChunkCache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var palette = CurrentPalette();
            if (palette is null)
            {
                return null;
            }

            var display = pixel.BuildColoredChunkDisplay(chunk, spans, out _, out _, out var ranges);
            if (display.Length == 0)
            {
                return null;
            }

            List<ValueSpan<TextRunProperties>>? styles = null;
            foreach (var range in ranges)
            {
                if (range.ScopeId >= palette.Length || palette[range.ScopeId] is not { } color)
                {
                    continue;
                }

                (styles ??= []).Add(new ValueSpan<TextRunProperties>(range.Start, range.Length, SyntaxRun(color).Style));
            }

            if (styles is null)
            {
                return null;
            }

            if (_coloredChunkCache.Count >= MaxCachedChunks)
            {
                ClearColoredChunkLayouts();
            }

            var layout = new TextLayout(display, _typeface, _fontSize, _foreground, textStyleOverrides: styles);
            _coloredChunkCache.Add(key, layout);
            ColoredTextCount++;
            return layout;
        }

        private SyntaxSpan[] LineSpans(int line)
        {
            if (_syntax is null || line < 0 || line >= _lines.Count)
            {
                return [];
            }

            if (_lineSpans.TryGetValue(line, out var cached))
            {
                return cached;
            }

            var spans = _syntax.SpansFor(line + 1, _lines[line]).ToArray();
            if (_lineSpans.Count >= MaxCachedLines)
            {
                _lineSpans.Clear();
            }

            _lineSpans.Add(line, spans);
            return spans;
        }

        private SyntaxColor?[]? CurrentPalette()
        {
            if (_syntax is null)
            {
                return null;
            }

            var dark = _cachedDarkTheme == true;
            if (!ReferenceEquals(_paletteSyntax, _syntax) || _paletteDark != dark)
            {
                _paletteSyntax = _syntax;
                _paletteDark = dark;
                _palette = _syntax.Palette(dark);
            }

            return _palette;
        }

        private SyntaxRunStyle SyntaxRun(SyntaxColor color)
        {
            if (!_syntaxStyles.TryGetValue(color, out var cached))
            {
                var brush = new ImmutableSolidColorBrush(
                    SyntaxContrast.ReadableColor(color, _cachedDarkTheme == true, _syntaxBackgrounds));
                var readable = new SyntaxColor(brush.Color.R, brush.Color.G, brush.Color.B);
                var properties = new GenericTextRunProperties(_typeface, _fontSize, foregroundBrush: brush);
                cached = new SyntaxRunStyle(readable, properties);
                _syntaxStyles.Add(color, cached);
            }

            return cached;
        }

        private void ClearContentCaches()
        {
            _measurementVersion++;
            _layoutFailed = false;
            _setLayoutError(false);
            _lineWidths = null;
            _measurementIndex = 0;
            _measuredLineCount = 0;
            _widthUpdateQueued = false;
            _setMeasuring(false);
            _contentCache.Clear();
            ClearChunkLayouts();
            ClearColoredTextCaches();
            _contents.Clear();
            _measurer?.Clear();
        }

        private static bool IsRecoverableLayoutError(Exception exception) =>
            exception is not OutOfMemoryException and not AccessViolationException;

        private void FailLayout(Exception exception)
        {
            if (_layoutFailed)
            {
                return;
            }

            _layoutFailed = true;
            var version = ++_measurementVersion;
            (Application.Current as App)?.LogCritical("Contents text layout failed",
                new InvalidOperationException(exception.GetType().Name));
            Dispatcher.UIThread.Post(() =>
            {
                if (version == _measurementVersion)
                {
                    _widthUpdateQueued = false;
                    _setMeasuring(false);
                    _setLayoutError(true);
                    InvalidateVisual();
                }
            }, DispatcherPriority.Loaded);
        }

        private void ClearChunkLayouts()
        {
            foreach (var layout in _chunkCache.Values)
            {
                layout.Dispose();
            }

            _chunkCache.Clear();
        }

        private void ClearColoredTextCaches()
        {
            ClearColoredSliceLayouts();
            ClearColoredChunkLayouts();
            _lineSpans.Clear();
            _syntaxStyles.Clear();
            _palette = null;
            _paletteSyntax = null;
            ColoredTextCount = 0;
        }

        private void ClearColoredSliceLayouts()
        {
            foreach (var entry in _coloredSliceCache.Values)
            {
                entry.Layout.Dispose();
            }

            _coloredSliceCache.Clear();
        }

        private void ClearColoredChunkLayouts()
        {
            foreach (var layout in _coloredChunkCache.Values)
            {
                layout.Dispose();
            }

            _coloredChunkCache.Clear();
        }

        private LineTexts GetLineTexts(int line)
        {
            if (_lineCache.TryGetValue(line, out var texts))
            {
                return texts;
            }

            if (_lineCache.Count >= MaxCachedLines)
            {
                _lineCache.Clear();
            }

            var body = _lines[line];
            if (body.Contains('\r'))
            {
                body = body.Replace("\r", string.Empty);
            }

            texts = new LineTexts(
                CreateText((line + 1).ToString(CultureInfo.InvariantCulture), _muted),
                CreateText(body, _foreground));
            _lineCache.Add(line, texts);
            return texts;
        }

        private static string Truncate(string value, int maxChars) =>
            value.Length <= maxChars ? value : string.Concat(value.AsSpan(0, maxChars - 1), "…");

        private void OnModelChanged(object? sender, EventArgs e)
        {
            _authorCache.Clear();
            _now = DateTimeOffset.Now;
            InvalidateVisual();
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
            {
                return;
            }

            _requestFocus();
            HideToolTip();
            var line = BlameLayout.LineAt(point.Position.Y, _rowHeight, _lines.Count);
            if (line < 0)
            {
                return;
            }

            if (!_showAuthorColumn)
            {
                PressText(e, line, point);
                return;
            }

            SetCurrentLine(line);
            if (point.Properties.IsLeftButtonPressed
                && e.ClickCount == 2
                && _columns.AreaAt(point.Position.X) == BlameArea.Author
                && CurrentCommit is { IsUncommitted: false } commit)
            {
                CommitActivated?.Invoke(this, commit);
            }
        }

        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_showAuthorColumn)
            {
                SetHover(-1);
                DragPointer(e);
                return;
            }

            var position = e.GetPosition(this);
            var line = BlameLayout.LineAt(position.Y, _rowHeight, _lines.Count);
            SetHover(line);
            if (line >= 0 && _columns.AreaAt(position.X) == BlameArea.Author && CommitAtLine(line) is not null)
            {
                var groupStart = _model!.Groups[_model.GroupIndexOfLine(line)].StartLine;
                if (_toolTipLine != groupStart)
                {
                    HideToolTip();
                    _toolTipLine = groupStart;
                    _toolTipTimer.Start();
                }
            }
            else
            {
                HideToolTip();
            }
        }

        private void SetHover(int line)
        {
            if (line < 0)
            {
                HideToolTip();
            }

            if (_hoverLine == line)
            {
                return;
            }

            var oldGroup = _model?.GroupIndexOfLine(_hoverLine) ?? -1;
            _hoverLine = line;
            if (oldGroup != (_model?.GroupIndexOfLine(line) ?? -1) || oldGroup < 0)
            {
                InvalidateVisual();
            }
        }

        private BlameCommit? CommitAtLine(int line) =>
            _model is { } model && model.LineCount == _lines.Count && line >= 0 ? model.CommitAt(line) : null;

        private void ShowToolTip()
        {
            _toolTipTimer.Stop();
            if (!_showAuthorColumn || _model is not { } model || CommitAtLine(_toolTipLine) is not { } commit)
            {
                return;
            }

            var group = model.Groups[model.GroupIndexOfLine(_toolTipLine)];
            var offsetY = _scrollViewer?.Offset.Y ?? 0;
            var top = Math.Max(group.StartLine * _rowHeight, offsetY);
            ToolTipPopup.PlacementRect = new Rect(0, top, _columns.AuthorWidth, _rowHeight);
            ToolTipPopup.Child = BuildToolTip(commit);
            ToolTipPopup.IsOpen = true;
        }

        public void RefreshToolTip()
        {
            if (_showAuthorColumn && ToolTipPopup.IsOpen && CommitAtLine(_toolTipLine) is { } commit)
            {
                ToolTipPopup.Child = BuildToolTip(commit);
            }
        }

        private void HideToolTip()
        {
            _toolTipTimer.Stop();
            _toolTipLine = -1;
            if (ToolTipPopup.IsOpen)
            {
                ToolTipPopup.IsOpen = false;
            }

            ToolTipPopup.Child = null;
        }

        private Control BuildToolTip(BlameCommit commit)
        {
            var captionSize = ResourceDouble("UiFont12", 12);
            var panel = new StackPanel { Spacing = UiTokens.Space(4), MaxWidth = ToolTipMaxWidth };
            if (commit.IsUncommitted)
            {
                panel.Children.Add(ToolTipLine("Uncommitted changes", _foreground, captionSize, null));
            }
            else
            {
                var date = $"{commit.AuthorTime.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture)} ({BlameAge.Describe(commit.AuthorTime, _now)})";
                panel.Children.Add(ToolTipLine(commit.Sha, _foreground, captionSize, UiTokens.MonoFontFamily));
                panel.Children.Add(ToolTipLine($"{commit.AuthorName} <{commit.AuthorMail}>", _foreground, captionSize, null));
                panel.Children.Add(ToolTipLine(date, _muted, captionSize, null));
                panel.Children.Add(ToolTipLine(MessageProvider?.Invoke(commit) ?? commit.Summary, _foreground, captionSize, null));
            }

            return new Border
            {
                Background = FindBrush("WpCardBrush", Brushes.White),
                BorderBrush = _border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(UiTokens.Space(8)),
                IsHitTestVisible = false,
                Child = panel,
            };
        }

        private static TextBlock ToolTipLine(string text, IBrush foreground, double fontSize, FontFamily? family)
        {
            var block = new TextBlock
            {
                Text = text,
                Foreground = foreground,
                FontSize = fontSize,
                TextWrapping = TextWrapping.Wrap,
            };
            if (family is not null)
            {
                block.FontFamily = family;
            }

            return block;
        }

        private double ResourceDouble(string key, double fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is double number ? number : fallback;

        private double ViewportHeight()
        {
            var viewportHeight = _scrollViewer?.Viewport.Height ?? Bounds.Height;
            return viewportHeight <= 0 ? Bounds.Height : viewportHeight;
        }

        private double ViewportWidth()
        {
            var viewportWidth = _scrollViewer?.Viewport.Width ?? 0;
            return viewportWidth > 0 ? viewportWidth : Bounds.Width;
        }

        private void EnsureThemeBrushes()
        {
            var dark = ActualThemeVariant == ThemeVariant.Dark;
            if (_cachedDarkTheme == dark)
            {
                return;
            }

            _cachedDarkTheme = dark;
            _lineCache.Clear();
            _authorCache.Clear();
            _numberCache.Clear();
            _contentCache.Clear();
            ClearChunkLayouts();
            ClearColoredTextCaches();
            _foreground = FindBrush("WpTextBrush", Brushes.Black);
            _muted = FindBrush("WpMutedBrush", Brushes.Gray);
            _border = FindBrush("WpBorderBrush", Brushes.Gray);
            _hover = FindBrush("WpHoverBrush", Brushes.Transparent);
            _currentNumber = FindBrush("WpSelBrush", Brushes.Transparent);
            _textSelectionBrush = FindBrush("WpSelectionBrush", Brushes.Transparent);
            _pending = FindBrush("WpHunkBrush", Brushes.Transparent);
            _accent = FindBrush("WoodpileAccentBrush", Brushes.Gray);
            _syntaxBackgrounds = SyntaxContrast.BackgroundKeys.Select(key =>
            {
                var color = (FindBrush(key, Brushes.White) as ISolidColorBrush)?.Color ?? Colors.White;
                return new Rgb(color.R, color.G, color.B);
            }).ToArray();
            for (var i = 0; i < _ageBrushes.Length; i++)
            {
                _ageBrushes[i] = FindBrush($"WpBlameAge{i}Brush", Brushes.Gray);
            }
        }

        private FormattedText CreateText(string text, IBrush foreground) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _fontSize, foreground);

        private static bool IsMonospace(Typeface typeface, double fontSize, double charWidth)
        {
            if (charWidth <= 0 || !double.IsFinite(charWidth))
            {
                return false;
            }

            foreach (var sample in new[] { "i", "W", "M", ".", " ", "0" })
            {
                var width = new FormattedText(
                    sample,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    fontSize,
                    Brushes.Black).WidthIncludingTrailingWhitespace;
                if (Math.Abs(width - charWidth) > Math.Max(0.01, charWidth * 0.001))
                {
                    return false;
                }
            }

            return true;
        }

        private IBrush FindBrush(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
                ? brush
                : fallback;

        private readonly record struct LineTexts(FormattedText Number, FormattedText Body);

        private readonly record struct AuthorTexts(FormattedText Sha, FormattedText? Name, FormattedText? Date);

        private readonly record struct SyntaxRunStyle(SyntaxColor Drawn, TextRunProperties Style);

        private readonly record struct ColoredSlice(TextLayout Layout, int StartCell);

        private readonly record struct SliceKey(int Line, int StartCell, int EndCell);

        private readonly record struct ChunkKey(int Line, int Chunk);

        private readonly record struct ContentSlice(FormattedText Body, int StartCell);

        private readonly record struct ContentsLine(MonoTextLine? Cell, ContentsLineLayout? Pixel)
        {
            public static ContentsLine FromCell(MonoTextLine cell) => new(cell, null);

            public static ContentsLine FromPixel(ContentsLineLayout pixel) => new(null, pixel);
        }
    }
}
