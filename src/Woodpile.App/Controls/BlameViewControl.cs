using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Woodpile.App.Themes;
using Woodpile.Core.Model;

namespace Woodpile.App.Controls;

/// <summary>
/// Shows the text of a file with the blame answer next to each line. It draws only the visible lines.
/// Use <see cref="ContextFlyout"/> for the context menu: a right click moves <see cref="CurrentLine"/> first.
/// </summary>
public sealed class BlameViewControl : Decorator
{
    public static readonly StyledProperty<IReadOnlyList<string>?> LinesProperty =
        AvaloniaProperty.Register<BlameViewControl, IReadOnlyList<string>?>(nameof(Lines));

    public static readonly StyledProperty<BlameModel?> ModelProperty =
        AvaloniaProperty.Register<BlameViewControl, BlameModel?>(nameof(Model));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<BlameViewControl, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<BlameViewControl, double>(nameof(DiffFontSize), MonoTextMetrics.DefaultFontSize);

    /// <summary>The selected line, 1-based as in the number column. 0 means no line.</summary>
    public static readonly StyledProperty<int> CurrentLineProperty =
        AvaloniaProperty.Register<BlameViewControl, int>(nameof(CurrentLine), 0, defaultBindingMode: BindingMode.TwoWay);

    private readonly BlameCanvas _canvas;

    public BlameViewControl()
    {
        Focusable = true;
        _canvas = new BlameCanvas(() => Focus());
        _canvas.CurrentLineChanged += (_, line) => SetCurrentValue(CurrentLineProperty, line + 1);
        _canvas.CommitActivated += (_, commit) => CommitActivated?.Invoke(this, commit);

        var scrollViewer = new ScrollViewer
        {
            Content = _canvas,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
        };
        _canvas.Attach(scrollViewer);
        Child = new Grid { Children = { scrollViewer, _canvas.ToolTipPopup } };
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

    public int CurrentLine
    {
        get => GetValue(CurrentLineProperty);
        set => SetValue(CurrentLineProperty, value);
    }

    public BlameCommit? CurrentCommit => _canvas.CurrentCommit;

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

    /// <summary>Selects the line (1-based) and scrolls so that it is visible.</summary>
    public void ScrollToLine(int line)
    {
        CurrentLine = line;
        _canvas.RevealCurrent();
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
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && _canvas.HandleKey(e))
        {
            e.Handled = true;
        }
    }

    private sealed class BlameCanvas : Control
    {
        private const int MaxCachedLines = 1024;
        private const double ToolTipMaxWidth = 480;
        private static readonly TimeSpan ToolTipDelay = TimeSpan.FromMilliseconds(450);
        private static readonly FontFamily DefaultMonoFamily = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono");

        private readonly Action _requestFocus;
        private readonly Dictionary<int, LineTexts> _lineCache = new();
        private readonly Dictionary<int, AuthorTexts> _authorCache = new();
        private readonly IBrush[] _ageBrushes = new IBrush[BlameAge.BucketCount];
        private readonly DispatcherTimer _toolTipTimer = new() { Interval = ToolTipDelay };
        private IReadOnlyList<string> _lines = [];
        private BlameModel? _model;
        private ScrollViewer? _scrollViewer;
        private bool? _cachedDarkTheme;
        private IBrush _foreground = Brushes.Black;
        private IBrush _muted = Brushes.Gray;
        private IBrush _border = Brushes.Gray;
        private IBrush _hover = Brushes.Transparent;
        private IBrush _selection = Brushes.Transparent;
        private IBrush _pending = Brushes.Transparent;
        private IBrush _accent = Brushes.Gray;
        private Typeface _typeface = new(DefaultMonoFamily);
        private double _fontSize = MonoTextMetrics.DefaultFontSize;
        private double _rowHeight = MonoTextMetrics.RowHeight(MonoTextMetrics.DefaultFontSize);
        private double _textHeight = 18.0;
        private double _gutterWidth = MonoTextMetrics.GutterWidth(MonoTextMetrics.DefaultFontSize);
        private BlameColumns _columns;
        private DateTimeOffset _now = DateTimeOffset.Now;
        private int _current = -1;
        private int _hoverLine = -1;
        private int _toolTipLine = -1;

        public BlameCanvas(Action requestFocus)
        {
            _requestFocus = requestFocus;
            ToolTipPopup = new Popup
            {
                Placement = PlacementMode.Right,
                PlacementTarget = this,
                IsLightDismissEnabled = false,
                HorizontalOffset = 8,
            };
            _toolTipTimer.Tick += (_, _) => ShowToolTip();
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerExited += (_, _) => SetHover(-1);
            SetFont(null, MonoTextMetrics.DefaultFontSize);
        }

        public event EventHandler<int>? CurrentLineChanged;

        public event EventHandler<BlameCommit>? CommitActivated;

        public Popup ToolTipPopup { get; }

        public Func<BlameCommit, string?>? MessageProvider { get; set; }

        public BlameCommit? CurrentCommit =>
            _model is { } model && _current >= 0 && _current < model.LineCount ? model.CommitAt(_current) : null;

        public IReadOnlyList<string> Lines
        {
            set
            {
                _lines = value;
                _lineCache.Clear();
                _authorCache.Clear();
                if (_current >= _lines.Count)
                {
                    SetCurrentLine(-1);
                }

                InvalidateMeasure();
                InvalidateVisual();
            }
        }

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

                OnModelChanged(this, EventArgs.Empty);
            }
        }

        public void SetFont(Typeface? typeface, double fontSize)
        {
            _fontSize = MonoTextMetrics.ClampFontSize(fontSize);
            _typeface = typeface ?? new Typeface(DefaultMonoFamily);
            _rowHeight = MonoTextMetrics.RowHeight(_fontSize);
            _gutterWidth = MonoTextMetrics.GutterWidth(_fontSize);
            var probe = CreateText("Ag", Brushes.Black);
            _textHeight = probe.Height;
            _columns = BlameColumns.Create(CreateText("0", Brushes.Black).Width, _gutterWidth);
            _lineCache.Clear();
            _authorCache.Clear();
            InvalidateMeasure();
            InvalidateVisual();
        }

        public void Attach(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
            scrollViewer.ScrollChanged += (_, _) =>
            {
                HideToolTip();
                InvalidateVisual();
            };
        }

        public void SetCurrentLine(int line)
        {
            line = line >= 0 && line < _lines.Count ? line : -1;
            if (_current == line)
            {
                return;
            }

            _current = line;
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

        public bool HandleKey(KeyEventArgs e)
        {
            if (_lines.Count == 0)
            {
                return false;
            }

            var group = e.KeyModifiers.HasFlag(KeyModifiers.Alt) && _model is not null && _current >= 0;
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
                    if (CurrentCommit is { IsUncommitted: false } commit)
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
            var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            return new Size(width, _lines.Count * _rowHeight);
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
            var width = Bounds.Width;
            var textRight = width - UiTokens.Thickness("WpScrollBarGutter").Right;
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

                var commit = group is { IsPending: false } g ? model!.Commits[g.CommitIndex] : null;
                if (commit is not null && groupIndex == hoverGroup)
                {
                    context.DrawRectangle(_hover, null, new Rect(0, y, width, _rowHeight));
                }

                if (i == _current)
                {
                    context.DrawRectangle(_selection, null, new Rect(_columns.GutterLeft, y, _gutterWidth, _rowHeight));
                }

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

                var texts = GetLineTexts(i);
                var textY = y + ((_rowHeight - _textHeight) / 2);
                context.DrawText(texts.Number, new Point(_columns.GutterRight - 6 - texts.Number.Width, textY));
                var clipWidth = Math.Max(0, textRight - _columns.TextLeft);
                using (context.PushClip(new Rect(_columns.TextLeft, y, clipWidth, _rowHeight)))
                {
                    context.DrawText(texts.Body, new Point(_columns.TextLeft, textY));
                }

                if (i == _current)
                {
                    context.DrawRectangle(null, framePen, new Rect(0.5, y + 0.5, Math.Max(0, width - 1), _rowHeight - 1));
                }
            }

            context.DrawRectangle(_border, null, new Rect(_columns.AuthorWidth, 0, 1, Bounds.Height));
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
            if (_model is not { } model || CommitAtLine(_toolTipLine) is not { } commit)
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
            if (ToolTipPopup.IsOpen && CommitAtLine(_toolTipLine) is { } commit)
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
            _foreground = FindBrush("WpTextBrush", Brushes.Black);
            _muted = FindBrush("WpMutedBrush", Brushes.Gray);
            _border = FindBrush("WpBorderBrush", Brushes.Gray);
            _hover = FindBrush("WpHoverBrush", Brushes.Transparent);
            _selection = FindBrush("WpSelBrush", Brushes.Transparent);
            _pending = FindBrush("WpHunkBrush", Brushes.Transparent);
            _accent = FindBrush("WoodpileAccentBrush", Brushes.Gray);
            for (var i = 0; i < _ageBrushes.Length; i++)
            {
                _ageBrushes[i] = FindBrush($"WpBlameAge{i}Brush", Brushes.Gray);
            }
        }

        private FormattedText CreateText(string text, IBrush foreground) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _fontSize, foreground);

        private IBrush FindBrush(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
                ? brush
                : fallback;

        private readonly record struct LineTexts(FormattedText Number, FormattedText Body);

        private readonly record struct AuthorTexts(FormattedText Sha, FormattedText? Name, FormattedText? Date);
    }
}
