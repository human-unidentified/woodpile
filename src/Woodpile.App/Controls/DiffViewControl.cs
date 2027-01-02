using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Woodpile.App.Highlighting;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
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

    public static readonly StyledProperty<bool> CompactLineHeightProperty =
        AvaloniaProperty.Register<DiffViewControl, bool>(nameof(CompactLineHeight));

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

    public static readonly StyledProperty<IReadOnlyList<ImageComparison>?> ImagesProperty =
        ImageDiffView.ImagesProperty.AddOwner<DiffViewControl>();

    public static readonly StyledProperty<ImageDiffMode> ImageModeProperty =
        ImageDiffView.ImageModeProperty.AddOwner<DiffViewControl>();

    private readonly DiffCanvas _canvas;
    private readonly ImageDiffView _imageView = new();
    private readonly ScrollViewer _scrollViewer;
    private readonly DiffChangeRuler _ruler;
    private readonly RowDefinition _imageRow = new(GridLength.Auto);
    private readonly RowDefinition _textRow = new(1, GridUnitType.Star);
    private readonly DiffFindBar _findBar;
    private IReadOnlyList<(int Line, int Start, int Length)> _matches = [];
    private int _currentMatch = -1;
    private IReadOnlyList<int> _selectedLineIndexes = [];
    private bool _canGoToPreviousChange;
    private bool _canGoToNextChange;

    public DiffViewControl()
    {
        _canvas = new DiffCanvas();
        _imageView.SetHeaderFont(_canvas.BoldTypeface, _canvas.TextSize);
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
        _scrollViewer = new ScrollViewer
        {
            Content = _canvas,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
        };

        _canvas.Attach(_scrollViewer);
        _findBar = new DiffFindBar { IsVisible = false };
        _findBar.TextChanged += (_, _) => UpdateFind();
        _findBar.NavigateRequested += (_, direction) => NavigateFind(direction);
        _findBar.CloseRequested += (_, _) => CloseFind();
        var grid = new Grid { RowDefinitions = [new RowDefinition(GridLength.Auto), _imageRow, _textRow] };
        grid.Children.Add(_findBar);
        Grid.SetRow(_imageView, 1);
        grid.Children.Add(_imageView);
        _imageView.PropertyChanged += (_, e) =>
        {
            if (e.Property == ImageDiffView.ImageModeProperty)
            {
                SetCurrentValue(ImageModeProperty, _imageView.ImageMode);
            }
        };
        Grid.SetRow(_scrollViewer, 2);
        grid.Children.Add(_scrollViewer);
        _ruler = new DiffChangeRuler(_canvas);
        Grid.SetRow(_ruler, 2);
        grid.Children.Add(_ruler);
        Child = grid;
    }

    /// <summary>Pictures of the diff. They take the whole view when there are no lines, else its upper two thirds.</summary>
    public IReadOnlyList<ImageComparison>? Images
    {
        get => GetValue(ImagesProperty);
        set => SetValue(ImagesProperty, value);
    }

    public ImageDiffMode ImageMode
    {
        get => GetValue(ImageModeProperty);
        set => SetValue(ImageModeProperty, value);
    }

    private void LayOutImages()
    {
        var hasImages = Images is { Count: > 0 };
        var hasText = !hasImages || Lines is { Count: > 0 };
        _imageRow.Height = hasImages ? new GridLength(2, GridUnitType.Star) : GridLength.Auto;
        _textRow.Height = hasText ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        _scrollViewer.IsVisible = hasText;
        _ruler.IsVisible = hasText;
    }

    public void OpenFind()
    {
        _findBar.IsVisible = true;
        UpdateFind();
        _findBar.FocusSearch();
    }

    private void CloseFind()
    {
        _findBar.IsVisible = false;
        _canvas.SetFindMatches([], -1);
        _canvas.Focus();
    }

    private void UpdateFind(bool navigate = true)
    {
        _matches = DiffFind.FindMatches(Lines ?? [], _findBar.SearchText, matchCase: false);
        _currentMatch = _matches.Count == 0 ? -1 : navigate ? 0 : Math.Clamp(_currentMatch, 0, _matches.Count - 1);
        _findBar.SetStatus(_currentMatch + 1, _matches.Count);
        _canvas.SetFindMatches(_matches, _currentMatch);
        if (navigate && _currentMatch >= 0)
        {
            _canvas.ShowFindLine(_matches[_currentMatch].Line);
        }
    }

    private void NavigateFind(int direction)
    {
        if (_matches.Count == 0)
        {
            return;
        }

        _currentMatch = (_currentMatch + direction + _matches.Count) % _matches.Count;
        _findBar.SetStatus(_currentMatch + 1, _matches.Count);
        _canvas.SetCurrentFind(_matches[_currentMatch]);
        _canvas.ShowFindLine(_matches[_currentMatch].Line);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.F && e.KeyModifiers == Shortcuts.PlatformModifier)
        {
            OpenFind();
            e.Handled = true;
        }
        else if (!e.Handled && _findBar.IsVisible && e.Key == Key.F3
            && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            NavigateFind(e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            e.Handled = true;
        }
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

    public bool CompactLineHeight
    {
        get => GetValue(CompactLineHeightProperty);
        set => SetValue(CompactLineHeightProperty, value);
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

    internal IReadOnlyList<Rect> DrawnFindMarks => _canvas.DrawnFindMarks;

    /// <summary>The header row that the last render kept at the top of the view, and its top in the view, for tests.</summary>
    internal (int Row, double Top)? DrawnStickyHeader => _canvas.DrawnStickyHeader is { } sticky
        ? (sticky.Row, sticky.Bar.Y - _scrollViewer.Offset.Y)
        : null;

    /// <summary>The file names of the drawn header bars, as shown, for tests.</summary>
    internal IReadOnlyList<string> DrawnHeaderNames => _canvas.DrawnHeaderNames.ToList();

    /// <summary>The width of one line number column, for tests.</summary>
    internal double NumberColumnWidth => _canvas.NumberColumnWidth;

    /// <summary>The colors of those texts, for tests.</summary>
    internal IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _canvas.DrawnSyntaxColors;

    /// <summary>The view drew the lines that it has now, for tests.</summary>
    internal bool HasDrawnItsLines => _canvas.HasDrawnItsLines;

    /// <summary>The marks over the scroll bar, for tests.</summary>
    internal IReadOnlyList<(Rect Place, DiffLineKind Kind)> DrawnChangeMarks => _ruler.Drawn;

    /// <summary>The height of a regular row, for tests.</summary>
    internal double RowHeight => _canvas.RowHeight;

    /// <summary>The height of a hunk header row, for tests.</summary>
    internal double HunkHeaderRowHeight => _canvas.HunkHeaderRowHeight;

    /// <summary>The measured height of one line of diff text, for tests.</summary>
    internal double TextHeight => _canvas.TextHeight;

    /// <summary>The top of a row, for tests.</summary>
    internal double RowTop(int row) => _canvas.RowTop(row);

    /// <summary>The height of a row, for tests.</summary>
    internal double RowHeightOf(int row) => _canvas.RowHeightOf(row);

    /// <summary>The row at a vertical position, for tests.</summary>
    internal int RowAt(double y) => _canvas.RowAt(y);

    /// <summary>The changed rows that the arrows are on, for tests.</summary>
    internal (int Start, int Count)? CurrentChange => _canvas.CurrentChange;

    /// <summary>The drawn hunk button rectangles, for tests.</summary>
    internal IReadOnlyList<Rect> HunkButtonRects => _canvas.HunkButtonRects;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ImageModeProperty)
        {
            _imageView.ImageMode = ImageMode;
        }
        else if (change.Property == ImagesProperty)
        {
            _imageView.Images = Images;
            LayOutImages();
        }
        else if (change.Property == LinesProperty)
        {
            _canvas.Lines = Lines ?? [];
            LayOutImages();
            if (_findBar.IsVisible)
            {
                UpdateFind(navigate: false);
            }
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
            _imageView.SetHeaderFont(_canvas.BoldTypeface, _canvas.TextSize);
        }
        else if (change.Property == CompactLineHeightProperty)
        {
            _canvas.CompactLineHeight = CompactLineHeight;
        }
    }
}
