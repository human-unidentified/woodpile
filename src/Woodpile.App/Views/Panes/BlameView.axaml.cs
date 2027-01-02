using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The blame page for one file. The window that shows it sets <see cref="ViewModel"/>.</summary>
public partial class BlameView : UserControl
{
    public static readonly StyledProperty<BlameViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<BlameView, BlameViewModel?>(nameof(ViewModel));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<BlameView, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<BlameView, double>(nameof(DiffFontSize), MonoTextMetrics.DefaultFontSize);

    private const double FileListMinPageWidth = 720;

    private BlameViewModel? _subscribed;
    private GridLength _fileListWidth = new(240);

    private readonly MenuItem _showInHistory = new() { Header = "Show in History" };
    private readonly MenuItem _blamePrevious = new() { Header = "Blame previous revision" };
    private readonly MenuItem _showChange = new() { Header = "Show change" };
    private readonly MenuItem _copySha = new() { Header = "Copy SHA" };
    private readonly MenuItem _copy = new() { Header = "Copy", InputGesture = new KeyGesture(Key.C, Shortcuts.PlatformModifier) };
    private readonly MenuItem _copyLine = new() { Header = "Copy line" };
    private readonly MenuItem _selectAll = new() { Header = "Select all", InputGesture = new KeyGesture(Key.A, Shortcuts.PlatformModifier) };

    public BlameView()
    {
        InitializeComponent();
        BlameControl.ContextFlyout = CreateLinesMenu();
        BlameControl.CommitActivated += (_, commit) =>
        {
            ViewModel?.ShowCommit(commit);
        };
        FindBox.KeyDown += OnFindBoxKeyDown;
        PageRoot.SizeChanged += (_, _) => UpdateFileListColumn();
    }

    /// <summary>Raised when the user asks to optimize the repository to speed up blame.</summary>
    public event EventHandler? OptimizeRequested;

    public BlameViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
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

    /// <summary>Gives the keyboard focus to the blame lines.</summary>
    public void FocusLines() => BlameControl.Focus();

    /// <summary>Closes the search box of Blame when it is open and returns the focus to the lines.</summary>
    public bool TryCloseFind()
    {
        if (ViewModel is not { IsFindVisible: true } viewModel)
        {
            return false;
        }

        viewModel.IsFindVisible = false;
        FocusLines();
        return true;
    }

    /// <summary>Focuses the ready lines, or the Close button while the file has only a state message.</summary>
    public bool TryFocusContent()
    {
        if (ViewModel is not { } viewModel)
        {
            return false;
        }

        return viewModel.IsReady ? BlameControl.Focus() : CloseButton.Focus();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewModelProperty)
        {
            AttachViewModel(ViewModel);
        }
        else if (change.Property == DiffTypefaceProperty)
        {
            BlameControl.DiffTypeface = DiffTypeface;
        }
        else if (change.Property == DiffFontSizeProperty)
        {
            BlameControl.DiffFontSize = DiffFontSize;
        }
    }

    /// <summary>Shows the search box and moves the focus to it.</summary>
    public void OpenFind()
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        viewModel.IsFindVisible = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, viewModel) && viewModel.IsFindVisible && FindBox.IsEffectivelyVisible)
                {
                    FindBox.Focus();
                    FindBox.SelectAll();
                }
            },
            DispatcherPriority.Loaded);
    }

    private void OnFindBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (BlameControl.HasSelection)
            {
                BlameControl.ClearSelection();
            }
            else
            {
                TryCloseFind();
                FocusLines();
            }
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            viewModel.Find(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
    }

    private async Task GoToLineAsync()
    {
        if (ViewModel is not { Lines.Count: > 0 } viewModel || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var answer = await new TextPromptDialog("Go to line", $"Line number (1 to {viewModel.Lines.Count})", viewModel.CurrentLine.ToString(System.Globalization.CultureInfo.InvariantCulture), "Go")
            .ShowDialog<string?>(owner);
        if (answer is null)
        {
            return;
        }

        if (int.TryParse(answer, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var line))
        {
            viewModel.GoToLine(line);
        }
        else
        {
            viewModel.ShowNotice("Enter a line number.");
        }

        FocusLines();
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, async () =>
        {
            base.OnKeyDown(e);
            if (e.Handled || ViewModel is not { } viewModel)
            {
                return;
            }

            if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Left)
            {
                e.Handled = true;
                await viewModel.GoBackCommand.ExecuteAsync(null);
            }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right)
            {
                e.Handled = true;
                await viewModel.GoForwardCommand.ExecuteAsync(null);
            }
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.OemOpenBrackets)
            {
                e.Handled = true;
                await viewModel.BlamePreviousAsync();
            }
            else if (e.KeyModifiers == Shortcuts.PlatformModifier && e.Key == Key.G)
            {
                e.Handled = true;
                await GoToLineAsync();
            }
            else if (e.Key == Key.F3 && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                e.Handled = true;
                viewModel.Find(forward: e.KeyModifiers == KeyModifiers.None);
            }
            else if (e.KeyModifiers == Shortcuts.PlatformModifier && e.Key == Key.C)
            {
                e.Handled = true;
                await CopyAsync(BlameControl.HasSelection ? BlameControl.SelectedText : viewModel.CurrentLineText);
            }
            // Avalonia opens the menu for the Menu key itself, but not for Shift+F10.
            else if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift && BlameControl.IsFocused)
            {
                e.Handled = true;
                BlameControl.RaiseEvent(new ContextRequestedEventArgs());
            }
        }, "Blame");
    }

    private MenuFlyout CreateLinesMenu()
    {
        _showInHistory.Click += (_, _) =>
        {
            if (ViewModel is { CurrentCommit: { } commit } viewModel)
            {
                viewModel.ShowCommit(commit);
            }
        };
        _blamePrevious.Click += async (_, _) =>
        {
            if (ViewModel is { } viewModel)
            {
                await viewModel.BlamePreviousAsync();
            }
        };
        _showChange.Click += async (_, _) => await ShowChangeAsync();
        _copySha.Click += async (_, _) => await CopyAsync(ViewModel?.CurrentCommit?.Sha);
        _copy.Click += async (_, _) => await CopyAsync(BlameControl.SelectedText);
        _copyLine.Click += async (_, _) => await CopyAsync(ViewModel?.CurrentLineText);
        _selectAll.Click += (_, _) => BlameControl.SelectAll();
        var flyout = new MenuFlyout
        {
            Items = { _showInHistory, _blamePrevious, _showChange, new Separator(), _copy, _copyLine, _copySha, _selectAll },
        };
        flyout.Opening += (_, _) =>
        {
            var commit = ViewModel?.CurrentCommit;
            var committed = commit is { IsUncommitted: false };
            _showInHistory.IsEnabled = committed && ViewModel!.ShowCommitEnabled;
            var uncommitted = committed ? null : "This line is not committed yet.";
            MainWindow.SetDisabledHint(
                _showInHistory, uncommitted ?? (ViewModel!.ShowCommitEnabled ? null : "History is not available in this window."));
            MainWindow.SetDisabledHint(_showChange, uncommitted);
            MainWindow.SetDisabledHint(_copySha, uncommitted);
            MainWindow.SetDisabledHint(_blamePrevious, uncommitted ?? "There is no earlier revision of this line.");
            MenuBuilder.SetDefault(_showInHistory, true);
            _showChange.IsEnabled = committed;
            _copySha.IsEnabled = committed;
            _blamePrevious.IsEnabled = committed && ViewModel!.CanBlamePrevious;
            _copy.IsEnabled = BlameControl.HasSelection;
            _copyLine.IsEnabled = ViewModel?.CurrentLineText is not null;
        };
        return flyout;
    }

    private async Task ShowChangeAsync()
    {
        if (ViewModel is not { CurrentCommit: { IsUncommitted: false } commit } viewModel
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var lines = await viewModel.ReadChangeAsync(commit);
        await new DiffPreviewDialog(
            "Change",
            $"{commit.ShortSha}  {commit.Summary}",
            lines,
            () => viewModel.ReadChangeAsync(commit, showsAll: true)).ShowDialog(owner);
    }

    private async Task CopyAsync(string? text) =>
        await ClipboardCopy.TrySetTextAsync(this, text, _ => ViewModel?.ShowNotice("Could not copy to the clipboard."));

    private void AttachViewModel(BlameViewModel? viewModel)
    {
        if (_subscribed is not null)
        {
            _subscribed.ScrollRequested -= OnScrollRequested;
            _subscribed.MatchScrollRequested -= OnMatchScrollRequested;
            _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribed.CommitMessageLoaded -= OnCommitMessageLoaded;
            _subscribed.OptimizeRequested -= OnOptimizeRequested;
            _subscribed.FileList.PropertyChanged -= OnFileListPropertyChanged;
        }

        _subscribed = viewModel;
        PageRoot.DataContext = viewModel;
        if (viewModel is null)
        {
            BlameControl.Clear();
            UpdateFileListColumn();
            return;
        }

        BlameControl.MessageProvider = viewModel.GetCommitMessage;
        viewModel.ScrollRequested += OnScrollRequested;
        viewModel.MatchScrollRequested += OnMatchScrollRequested;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.CommitMessageLoaded += OnCommitMessageLoaded;
        viewModel.OptimizeRequested += OnOptimizeRequested;
        viewModel.FileList.PropertyChanged += OnFileListPropertyChanged;
        UpdateFileListColumn();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Another path or a closed page starts at the top. A reload of the same file keeps its place.
        if (e.PropertyName == nameof(BlameViewModel.Path) ||
            (e.PropertyName == nameof(BlameViewModel.State) && ViewModel?.State == BlameState.Idle))
        {
            BlameControl.ScrollToTop();
        }
    }

    private void OnFileListPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BlameFilesViewModel.HasItems))
        {
            UpdateFileListColumn();
        }
    }

    // A narrow page gives all its width to the lines. The header arrows still change the file.
    private void UpdateFileListColumn()
    {
        var show = ViewModel?.FileList.HasItems == true && PageRoot.Bounds.Width >= FileListMinPageWidth;
        if (show == FileListBox.IsVisible)
        {
            return;
        }

        var column = Body.ColumnDefinitions[0];
        if (show)
        {
            column.Width = _fileListWidth;
            column.MinWidth = 160;
            Body.ColumnDefinitions[2].MinWidth = 320;
        }
        else
        {
            _fileListWidth = column.Width;
            column.MinWidth = 0;
            column.Width = new GridLength(0);
            Body.ColumnDefinitions[2].MinWidth = 0;
        }

        FileListBox.IsVisible = show;
        FileSplitter.IsVisible = show;
    }

    private void OnOptimizeRequested(object? sender, EventArgs e) => OptimizeRequested?.Invoke(this, EventArgs.Empty);

    private void OnScrollRequested(object? sender, int line)
    {
        var viewModel = ViewModel;
        var lines = viewModel?.Lines;
        if (viewModel is null || lines is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, viewModel) && ReferenceEquals(viewModel.Lines, lines) &&
                    viewModel.CurrentLine == line && line >= 1 && line <= lines.Count)
                {
                    BlameControl.ScrollToLine(line);
                }
            },
            DispatcherPriority.Loaded);
    }

    private void OnMatchScrollRequested(int line, int characterIndex, int length)
    {
        var viewModel = ViewModel;
        var lines = viewModel?.Lines;
        if (viewModel is null || lines is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, viewModel) && ReferenceEquals(viewModel.Lines, lines) &&
                    viewModel.CurrentLine == line && line >= 1 && line <= lines.Count)
                {
                    BlameControl.ScrollToMatch(line, characterIndex, length);
                }
            },
            DispatcherPriority.Loaded);
    }

    private void OnCommitMessageLoaded(object? sender, string sha) => BlameControl.RefreshToolTip();
}
