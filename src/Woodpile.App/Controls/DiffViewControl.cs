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

    /// <summary>The width of one line number column, for tests.</summary>
    internal double NumberColumnWidth => _canvas.NumberColumnWidth;

    /// <summary>The colors of those texts, for tests.</summary>
    internal IReadOnlyCollection<SyntaxColor> DrawnSyntaxColors => _canvas.DrawnSyntaxColors;

    /// <summary>The view drew the lines that it has now, for tests.</summary>
    internal bool HasDrawnItsLines => _canvas.HasDrawnItsLines;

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
        else if (change.Property == CompactLineHeightProperty)
        {
            _canvas.CompactLineHeight = CompactLineHeight;
        }
    }
}
