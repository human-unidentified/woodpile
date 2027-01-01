using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Shows one commit: its header, its files and their diff. It only reads.</summary>
public sealed partial class CommitWindow : Window
{
    private const double DefaultFilesWidth = 320;
    private const double MinFilesWidth = 160;
    private const int CascadeStep = 32;

    private readonly Action<CommitWindowState>? _saveState;
    private readonly int _cascadeIndex;
    private readonly bool _hasSavedPosition;
    private CommitFilesListSync? _filesSync;
    private CommitWindowViewModel? _viewModel;
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _placementReady;
    private bool _hasNormalPosition;

    public CommitWindow()
    {
        InitializeComponent();
        FilesList.AddHandler(KeyDownEvent, OnFilesKeyDown, RoutingStrategies.Tunnel);
        FilesList.AddHandler(Button.ClickEvent, OnFolderChevronClick);
    }

    public CommitWindow(
        CommitWindowViewModel viewModel,
        CommitWindowState saved,
        int cascadeIndex,
        Action<CommitWindowState> saveState) : this()
    {
        _viewModel = viewModel;
        _saveState = saveState;
        _cascadeIndex = cascadeIndex;
        DataContext = viewModel;
        WindowFonts.Attach(this);

        var sync = new CommitFilesListSync(FilesList, () => _viewModel?.Details);
        _filesSync = sync;
        viewModel.Details.CommitSelectionChanged += sync.ApplySelection;
        viewModel.Details.CommitRowsClearing += sync.OnRowsClearing;
        viewModel.Details.CommitRowsShown += sync.ShowRows;
        FilesList.SizeChanged += sync.OnSizeChanged;

        Width = Math.Max(MinWidth, saved.Width ?? Width);
        Height = Math.Max(MinHeight, saved.Height ?? Height);
        _normalSize = new Size(Width, Height);
        BodyGrid.ColumnDefinitions[0].Width = new GridLength(Math.Max(MinFilesWidth, saved.FilesWidth > 0 ? saved.FilesWidth : DefaultFilesWidth));
        BodyGrid.ColumnDefinitions[0].MinWidth = MinFilesWidth;
        if (saved.X is int x && saved.Y is int y)
        {
            _normalPosition = new PixelPoint(x + (CascadeStep * cascadeIndex), y + (CascadeStep * cascadeIndex));
            _hasNormalPosition = true;
            _hasSavedPosition = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = _normalPosition;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        viewModel.CloseRequested += Close;
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        PositionChanged += (_, _) =>
        {
            if (_placementReady
                && WindowState == WindowState.Normal
                && WindowPlacement.CanReportScreenPosition(this))
            {
                _normalPosition = Position;
                _hasNormalPosition = true;
            }
        };
        Resized += (_, _) =>
        {
            if (_placementReady && WindowState == WindowState.Normal)
            {
                _normalSize = ClientSize;
            }
        };
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (WindowPlacement.CanReportScreenPosition(this))
        {
            var position = Position;
            if (!_hasSavedPosition && _cascadeIndex > 0)
            {
                position = new PixelPoint(position.X + (CascadeStep * _cascadeIndex), position.Y + (CascadeStep * _cascadeIndex));
            }

            if (WindowState == WindowState.Normal)
            {
                position = WindowPlacement.EnsureVisible(this, position, Width, Height);
                if (position != Position)
                {
                    Position = position;
                }

                _normalPosition = Position;
                _normalSize = ClientSize;
                _hasNormalPosition = true;
            }
        }
        else if (WindowState == WindowState.Normal)
        {
            _normalSize = ClientSize;
        }

        _placementReady = true;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            if (WindowPlacement.CanReportScreenPosition(this))
            {
                _normalPosition = Position;
                _hasNormalPosition = true;
            }

            _normalSize = ClientSize;
        }

        var offset = CascadeStep * _cascadeIndex;
        var filesWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;
        _saveState?.Invoke(new CommitWindowState(
            _hasNormalPosition ? _normalPosition.X - offset : null,
            _hasNormalPosition ? _normalPosition.Y - offset : null,
            _normalSize.Width,
            _normalSize.Height,
            WindowState == WindowState.Maximized,
            filesWidth > MinFilesWidth ? filesWidth : 0));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not { } viewModel || _filesSync is not { } sync)
        {
            return;
        }

        viewModel.CloseRequested -= Close;
        viewModel.Details.CommitSelectionChanged -= sync.ApplySelection;
        viewModel.Details.CommitRowsClearing -= sync.OnRowsClearing;
        viewModel.Details.CommitRowsShown -= sync.ShowRows;
        FilesList.SizeChanged -= sync.OnSizeChanged;
        DiffHost.Lines = null;
        viewModel.Dispose();
        DataContext = null;
        _filesSync = null;
        _viewModel = null;
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (e.Handled || _viewModel is not { } viewModel)
            {
                return;
            }

            if (e.Key == Key.W && e.KeyModifiers == Shortcuts.PlatformModifier)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await viewModel.LoadAsync();
            }
        }, "Commit window");
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is { } viewModel)
            {
                await ClipboardCopy.TrySetTextAsync(this, viewModel.Commit.Sha);
            }
        }, "Copy commit SHA");
    }

    private void OnFilesSelectionChanged(object? _, SelectionChangedEventArgs _1) => _filesSync?.OnSelectionChanged();

    private async void OnFilesKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is not { Details: { CommitFileRows: { } rows } details })
            {
                return;
            }

            if (e.KeyModifiers == Shortcuts.PlatformModifier && e.Key == Key.A)
            {
                e.Handled = true;
                FilesList.SelectAll();
            }
            else if (e.KeyModifiers == Shortcuts.PlatformModifier && e.Key == Key.C)
            {
                var paths = details.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await ClipboardCopy.TrySetTextAsync(this, string.Join(Environment.NewLine, paths));
                }
            }
            else if (e.KeyModifiers == KeyModifiers.None && RowOf(e.Source) is { } row)
            {
                var (action, target) = TreeKeys.ActionFor(rows, row, e.Key);
                if (action == TreeKeyAction.None)
                {
                    return;
                }

                e.Handled = true;
                if (action == TreeKeyAction.Select)
                {
                    details.SelectCommitRows([target]);
                }
                else
                {
                    details.SetCommitFolderExpanded((FileFolderRow)target, action == TreeKeyAction.Expand);
                }

                FocusRow(target);
            }
        }, "Commit files");
    }

    private ITreeRow? RowOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ITreeRow
        ?? FilesList.SelectedItem as ITreeRow;

    private void FocusRow(ITreeRow row)
    {
        FilesList.ScrollIntoView(row);
        FilesList.UpdateLayout();
        FilesList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private void OnFolderChevronClick(object? _, RoutedEventArgs e)
    {
        if (e.Source is TreeChevron { DataContext: FileFolderRow folder })
        {
            e.Handled = true;
            _viewModel?.Details.SetCommitFolderExpanded(folder, !folder.IsExpanded);
        }
    }

    private void OnFilesDoubleTapped(object? _, TappedEventArgs e)
    {
        if (!TreeChevron.IsSourceOf(e)
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is FileFolderRow folder)
        {
            e.Handled = true;
            _viewModel?.Details.SetCommitFolderExpanded(folder, !folder.IsExpanded);
        }
    }
}
