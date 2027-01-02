using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

/// <summary>Shows one commit: its header, its files and their diff. It only reads.</summary>
public sealed partial class CommitWindow : Window
{
    private const double DefaultFilesWidth = 280;
    private const double MinFilesWidth = 160;
    private const double MinDiffWidth = 360;
    private const double AutoHeaderRatio = 0.45;
    private const double MaxHeaderRatio = 0.6;
    private const int CascadeStep = 32;

    private readonly Action<CommitWindowState>? _saveState;
    private readonly int _cascadeIndex;
    private readonly bool _hasSavedPosition;
    private readonly MainWindow? _host;
    private double _filesWidth;
    private double _headerHeight;
    private bool _initialFocusDone;
    private CommitFilesListSync? _filesSync;
    private CommitWindowViewModel? _viewModel;
    private readonly FileActionsFlow? _fileActions;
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
        MainWindow host,
        CommitWindowState saved,
        int cascadeIndex,
        Action<CommitWindowState> saveState) : this()
    {
        _host = host;
        if (host.DataContext is MainWindowViewModel owner)
        {
            _fileActions = owner.CreateFileActions(new AvaloniaDialogs(() => this), text => owner.StatusMessage = text);
        }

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
        viewModel.Details.CommitRowsShown += OnRowsShown;
        FilesList.SizeChanged += sync.OnSizeChanged;
        if (host.DataContext is MainWindowViewModel main)
        {
            FilesTreeToggle.DataContext = main;
        }

        _filesWidth = saved.FilesWidth;
        _headerHeight = saved.HeaderHeight;
        DiffHost.FindControl<Border>("Header")!.SizeChanged += (_, e) => FilesHeader.Height = e.NewSize.Height;
        BodyGrid.SizeChanged += (_, _) => UpdateFilesWidth();
        SizeChanged += (_, _) => UpdateHeaderHeight();
        MetaRow.SizeChanged += (_, _) => UpdateHeaderHeight();
        BodyScroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                UpdateHeaderHeight();
            }
        };

        Width = Math.Max(MinWidth, saved.Width ?? Width);
        Height = Math.Max(MinHeight, saved.Height ?? Height);
        _normalSize = new Size(Width, Height);
        BodyGrid.ColumnDefinitions[0].MinWidth = MinFilesWidth;
        BodyGrid.ColumnDefinitions[2].MinWidth = MinDiffWidth;
        UpdateFilesWidth();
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
        _saveState?.Invoke(new CommitWindowState(
            _hasNormalPosition ? _normalPosition.X - offset : null,
            _hasNormalPosition ? _normalPosition.Y - offset : null,
            _normalSize.Width,
            _normalSize.Height,
            WindowState == WindowState.Maximized,
            _filesWidth,
            _headerHeight));
    }

    // A small window narrows the list on screen and keeps the saved width.
    private void UpdateFilesWidth()
    {
        var width = Math.Max(MinFilesWidth, _filesWidth > 0 ? _filesWidth : DefaultFilesWidth);
        if (BodyGrid.Bounds.Width > 0)
        {
            var room = BodyGrid.Bounds.Width - BodyGrid.ColumnDefinitions[1].ActualWidth - MinDiffWidth;
            width = Math.Min(width, Math.Max(MinFilesWidth, room));
        }

        BodyGrid.ColumnDefinitions[0].Width = new GridLength(width);
    }

    private void OnFilesSplitterDragCompleted(object? sender, VectorEventArgs e) =>
        _filesWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;

    // The header is as high as its text. The maximum only cuts the body, which then scrolls.
    private void UpdateHeaderHeight()
    {
        var height = ClientSize.Height > 0 ? ClientSize.Height : Height;
        var wanted = _headerHeight > 0
            ? Math.Min(_headerHeight, height * MaxHeaderRatio)
            : height * AutoHeaderRatio;
        HeaderBorder.MaxHeight = Math.Max(MinHeaderHeight(), Math.Floor(wanted));
    }

    // The subject, the meta row and one line of the body.
    private double MinHeaderHeight()
    {
        var bottom = MetaRow.TranslatePoint(new Point(0, MetaRow.Bounds.Height), HeaderBorder)?.Y ?? 0;
        var bodyLine = BodyScroll.IsVisible ? Math.Ceiling(BodyText.FontSize * 1.5) : 0;
        return Math.Ceiling(bottom + bodyLine + HeaderBorder.Padding.Bottom + HeaderBorder.BorderThickness.Bottom);
    }

    private void OnHeaderSplitterDragDelta(object? sender, VectorEventArgs e)
    {
        if (e.Vector.Y == 0)
        {
            return;
        }

        var min = MinHeaderHeight();
        var natural = HeaderBorder.Bounds.Height - BodyScroll.Viewport.Height + BodyScroll.Extent.Height;
        var max = Math.Max(min, Math.Min(natural, Math.Floor(ClientSize.Height * MaxHeaderRatio)));
        _headerHeight = Math.Clamp(HeaderBorder.Bounds.Height + e.Vector.Y, min, max);
        UpdateHeaderHeight();
    }

    private void OnHeaderSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        _headerHeight = 0;
        UpdateHeaderHeight();
    }

    private void OnRowsShown(double? offset, bool reveal) =>
        Dispatcher.UIThread.Post(FocusFirstFile, DispatcherPriority.Background);

    private void FocusFirstFile()
    {
        if (_initialFocusDone || _viewModel is null || FilesList.ItemCount == 0)
        {
            return;
        }

        _initialFocusDone = true;
        var focused = FocusManager?.GetFocusedElement();
        if (focused is not null && !ReferenceEquals(focused, this))
        {
            return;
        }

        var index = Math.Max(0, FilesList.SelectedIndex);
        FilesList.ScrollIntoView(index);
        FilesList.UpdateLayout();
        FilesList.ContainerFromIndex(index)?.Focus();
    }

    private async void OnShowInHistoryClick(object? sender, RoutedEventArgs e) =>
        await UiErrorBoundary.RunUiAsync(this, () => ShowInHistoryAsync(_viewModel?.Commit.Sha), "Show in History");

    private async void OnParentClick(object? sender, RoutedEventArgs e) =>
        await UiErrorBoundary.RunUiAsync(
            this,
            () => ShowInHistoryAsync((sender as Button)?.DataContext is SidebarRefItem parent ? parent.Sha : null),
            "Show in History");

    private Task ShowInHistoryAsync(string? sha) =>
        _viewModel is { } viewModel && _host is { } host && !string.IsNullOrEmpty(sha)
            ? host.ShowCommitInHistoryAsync(viewModel.Tab, sha)
            : Task.CompletedTask;

    private void OnMessageContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is SelectableTextBlock text && _viewModel is { } viewModel)
        {
            e.Handled = true;
            CommitMenus.ShowMessageMenu(
                text,
                viewModel.Details.CommitFullMessage,
                message => ClipboardCopy.TrySetTextAsync(this, message),
                (action, title) => UiErrorBoundary.RunUiAsync(this, action, title));
        }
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
        viewModel.Details.CommitRowsShown -= OnRowsShown;
        FilesList.SizeChanged -= sync.OnSizeChanged;
        DiffHost.Lines = null;
        FilesTreeToggle.DataContext = null;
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
            else if (e.Key == Key.D && e.KeyModifiers == Shortcuts.PlatformModifier
                && viewModel.Details is { IsCommitFilesStale: false, SelectedCommitFile: { } file })
            {
                e.Handled = true;
                await OpenExternalDiffAsync(ExternalDiffRequest.Commit(file.Path, file.OldPath, viewModel.Commit.Sha));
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

            if (MainWindow.IsContextMenuKey(e) && e.Source is ListBoxItem item)
            {
                e.Handled = true;
                item.RaiseEvent(new ContextRequestedEventArgs());
            }
            else if (e.KeyModifiers == Shortcuts.PlatformModifier && e.Key == Key.A)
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

    private void OnFilesContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_viewModel is not { Details: { IsCommitFilesStale: false } details } viewModel
            || _host is not { } host
            || _fileActions is not { } actions
            || RowOf(e.Source) is not { } row)
        {
            return;
        }

        e.Handled = true;
        if (!details.SelectedCommitRows.Contains(row))
        {
            details.SelectCommitRows([row]);
        }

        var flyout = new MenuFlyout();
        var menu = new FileMenu(flyout, (action, title) => UiErrorBoundary.RunUiAsync(this, action, title));
        Task CopyAsync(string text) => ClipboardCopy.TrySetTextAsync(this, text);
        if (details.SelectedCommitRows is [CommitFileRow { File: var file }])
        {
            var tab = viewModel.Tab;
            var sha = viewModel.Commit.Sha;
            var snapshot = new RepositoryFileSnapshot(
                tab.RepoPath, sha, file.BlobOid ?? string.Empty, file.Path, null, file.Kind, Mode: file.Mode);
            menu.OpenSnapshot(actions, tab.Session, snapshot, tab.LifetimeToken);
            flyout.Items.Add(new Separator());
            menu.CopyPath(file.Path, CopyAsync);
            flyout.Items.Add(new Separator());
            menu.FileHistoryAtCommit(host.BrowserFlow, tab, sha, file.Path, file.Kind, comparison: false);
            menu.ExternalDiff(ExternalDiffRequest.Commit(file.Path, file.OldPath, sha), OpenExternalDiffAsync);
        }
        else
        {
            const string OneFile = "Select one file.";
            var paths = string.Join(Environment.NewLine, details.SelectedCommitFiles.Select(file => file.Path));
            menu.Add("Open", () => Task.CompletedTask, string.Empty, OneFile);
            flyout.Items.Add(new Separator());
            menu.Add("Copy paths", () => CopyAsync(paths), "Copy the repository-relative paths of these files.", null);
            flyout.Items.Add(new Separator());
            menu.Add("File history at this commit in Browse files", () => Task.CompletedTask, string.Empty, OneFile);
            menu.Add("External diff", () => Task.CompletedTask, string.Empty, OneFile);
        }

        flyout.ShowAt(FilesList, showAtPointer: true);
    }

    private Task OpenExternalDiffAsync(ExternalDiffRequest request) =>
        _viewModel is { } viewModel && _host is { } host
            ? host.OpenExternalDiffFromCommitWindowAsync(viewModel.Tab, request)
            : Task.CompletedTask;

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
