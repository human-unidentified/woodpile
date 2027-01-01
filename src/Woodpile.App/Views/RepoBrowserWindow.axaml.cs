using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed partial class RepoBrowserWindow : Window
{
    private const double DefaultTreeWidth = 280;
    private const double MinTreeWidth = 160;
    private const int CascadeStep = 32;

    private readonly Action<BrowserWindowState>? _saveState;
    private readonly int _cascadeIndex;
    private readonly bool _hasSavedPosition;
    private RepoBrowserViewModel? _viewModel;
    private BlameViewModel? _watchedBlame;
    private PendingFocusTarget _pendingFocus;
    private IInputElement? _pendingFocusOrigin;
    private bool _focusApplyQueued;
    private bool _settingFocus;
    private int _focusApplyAttempts;
    private bool _wasFilterActive;
    private bool _suppressFilterTreeRestore;
    private int _filterFocusVersion;
    private int _treeFocusIntentVersion;
    private bool _filterClickMayContinue;
    private double? _treeScrollBeforeFilter;
    private string? _treeSelectionPathBeforeFilter;
    private bool _treeRootBeforeFilter;
    private double _filterScrollOffset;
    private bool _restoringFilterScroll;
    private bool _closeConfirmed;
    private bool _closePromptOpen;

    internal async Task<BrowserPathSelection> SelectRequestAsync(
        BrowserNavigationRequest request,
        CancellationToken cancellationToken)
    {
        if (_viewModel is not { } viewModel)
        {
            return BrowserPathSelection.Superseded;
        }

        var result = await viewModel.NavigateAsync(
            request.Path, request.Kind, request.Reference, cancellationToken);
        if (result is BrowserPathSelection.Exact or BrowserPathSelection.Fallback
            && ReferenceEquals(_viewModel, viewModel)
            && !cancellationToken.IsCancellationRequested)
        {
            viewModel.DetailMode = request.Mode;
        }

        return result;
    }
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _placementReady;
    private bool _hasNormalPosition;

    public RepoBrowserWindow()
    {
        InitializeComponent();
        ToolTip.SetTip(FilterBox, Shortcuts.Format("Filter files by part of the path. Ctrl+P focuses this filter; Enter opens a match and Esc clears it."));
        ToolTip.SetTip(ContentsModeButton, Shortcuts.Format("Show Contents (Ctrl+1). In the main window, Ctrl+1 selects the Bottom layout."));
        ToolTip.SetTip(HistoryModeButton, Shortcuts.Format("Show History (Ctrl+2). In the main window, Ctrl+2 selects the Right layout."));
        ToolTip.SetTip(BlameModeButton, Shortcuts.Format("Show Blame (Ctrl+3). In the main window, Ctrl+3 selects the Off layout."));
        ToolTip.SetShowOnDisabled(BlameModeButton, true);
        TreeList.AddHandler(KeyDownEvent, OnTreeKeyDown, RoutingStrategies.Tunnel);
        FilterBox.AddHandler(KeyDownEvent, OnFilterKeyDown, RoutingStrategies.Tunnel);
        FilterList.AddHandler(KeyDownEvent, OnFilterListKeyDown, RoutingStrategies.Tunnel);
        FilterList.AddHandler(ScrollViewer.ScrollChangedEvent, OnFilterListScrollChanged);
        // ListBox marks Enter handled before a bubble handler on it can run.
        RefList.AddHandler(KeyDownEvent, OnRefListKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnUserPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnFilterShortcutKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnUserKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, OnWindowGotFocus, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public RepoBrowserWindow(
        RepoBrowserViewModel viewModel,
        BrowserWindowState saved,
        int cascadeIndex,
        Action<BrowserWindowState> saveState) : this()
    {
        _viewModel = viewModel;
        _saveState = saveState;
        _cascadeIndex = cascadeIndex;
        DataContext = viewModel;
        WindowFonts.Attach(this);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        WatchBlame(viewModel.Blame);
        ContentsView.EntryOpener = OpenContentsEntryAsync;
        ContentsView.LineBlamer = BlameContentsLine;

        Width = Math.Max(MinWidth, saved.Width ?? Width);
        Height = Math.Max(MinHeight, saved.Height ?? Height);
        _normalSize = new Size(Width, Height);
        if (saved.X is int savedX && saved.Y is int savedY)
        {
            _normalPosition = new PixelPoint(savedX + (CascadeStep * cascadeIndex), savedY + (CascadeStep * cascadeIndex));
            _hasNormalPosition = true;
        }

        BodyGrid.ColumnDefinitions[0].Width = new GridLength(Math.Max(MinTreeWidth, saved.TreeWidth > 0 ? saved.TreeWidth : DefaultTreeWidth));
        BodyGrid.ColumnDefinitions[0].MinWidth = MinTreeWidth;
        if (saved.X is int x && saved.Y is int y)
        {
            _hasSavedPosition = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x + (CascadeStep * cascadeIndex), y + (CascadeStep * cascadeIndex));
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        viewModel.CloseRequested += CloseWithoutConfirmation;
        viewModel.RowsResetting += OnRowsResetting;
        viewModel.ContentsScrollRequested += OnContentsScrollRequested;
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
        if (!_closeConfirmed && e.CloseReason != WindowCloseReason.OSShutdown)
        {
            e.Cancel = true;
            if (!_closePromptOpen)
            {
                Dispatcher.UIThread.Post(async () => await UiErrorBoundary.RunUiAsync(this, ConfirmCloseAsync, "Close Browse files"));
            }

            return;
        }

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
        var treeWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;
        _saveState?.Invoke(new BrowserWindowState(
            _hasNormalPosition ? _normalPosition.X - offset : null,
            _hasNormalPosition ? _normalPosition.Y - offset : null,
            _normalSize.Width,
            _normalSize.Height,
            WindowState == WindowState.Maximized,
            treeWidth > MinTreeWidth ? treeWidth : 0));
    }

    internal void CloseWithoutConfirmation()
    {
        _closeConfirmed = true;
        Close();
    }

    private async Task ConfirmCloseAsync()
    {
        if (_closePromptOpen || _closeConfirmed || !IsVisible)
        {
            return;
        }

        _closePromptOpen = true;
        bool confirmed;
        try
        {
            confirmed = await new CloseConfirmationFlow(new AvaloniaDialogs(() => this)).BrowseAsync();
        }
        finally
        {
            _closePromptOpen = false;
        }

        if (confirmed)
        {
            CloseWithoutConfirmation();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is { } viewModel)
        {
            CancelPendingFocus();
            _wasFilterActive = false;
            _suppressFilterTreeRestore = false;
            ++_filterFocusVersion;
            _treeScrollBeforeFilter = null;
            _treeSelectionPathBeforeFilter = null;
            _filterScrollOffset = 0;
            if (_watchedBlame is not null)
            {
                _watchedBlame.PropertyChanged -= OnBlamePropertyChanged;
                _watchedBlame = null;
            }

            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.CloseRequested -= CloseWithoutConfirmation;
            viewModel.RowsResetting -= OnRowsResetting;
            viewModel.ContentsScrollRequested -= OnContentsScrollRequested;
            BlameHost.ViewModel = null;
            ContentsView.Cleanup();
            HistoryView.Cleanup();
            DataContext = null;
            viewModel.Dispose();
            _viewModel = null;
        }
    }

    private void OnContentsScrollRequested(object? sender, RepoContentsScrollTarget target)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var generation = viewModel.ContentsGeneration;
        var version = viewModel.ContentsScrollVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(_viewModel, viewModel) &&
                    viewModel.IsCurrentContentsScroll(generation, version, target))
                {
                    ContentsView.ScrollToMatch(target);
                }
            },
            DispatcherPriority.Loaded);
    }

    private async void OnChevronClick(object? sender, RoutedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is { } viewModel && sender is Control { DataContext: RepoTreeRow row })
            {
                e.Handled = true;
                await viewModel.ToggleAsync(row);
            }
        }, "Browse files");
    }

    private async void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is { } viewModel
                && !TreeChevron.IsSourceOf(e)
                && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: RepoTreeRow row })
            {
                await viewModel.ToggleAsync(row);
            }
        }, "Browse files");
    }

    private async void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is not { SelectedRow: { } row } viewModel)
            {
                return;
            }

            if ((e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
                || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift))
            {
                e.Handled = true;
                ShowFileActionsMenu(TreeList, viewModel, viewModel.CaptureFileSnapshot(), showAtPointer: false);
                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            e.Handled = e.Key is Key.Left or Key.Right or Key.Enter;
            var (action, target) = TreeKeys.ActionFor(viewModel.Rows, row, e.Key);
            if (action == TreeKeyAction.Select)
            {
                viewModel.SelectedRow = target;
            }
            else if (action != TreeKeyAction.None)
            {
                await viewModel.ToggleAsync(target);
            }
            else if (e.Key == Key.Enter)
            {
                RequestFocus(PendingFocusTarget.Contents);
                viewModel.DetailMode = BrowserDetailMode.Contents;
            }
        }, "Browse files");
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) =>
        await UiErrorBoundary.RunUiAsync(this, RefreshAsync, "Browse files");

    private void OnBreadcrumbClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && _viewModel is { } viewModel)
        {
            viewModel.SelectBreadcrumb(path);
        }
    }

    private void OnContentsModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (_viewModel is { } viewModel)
        {
            viewModel.DetailMode = BrowserDetailMode.Contents;
        }
    }

    private void OnHistoryModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (_viewModel is { } viewModel)
        {
            RequestFocus(PendingFocusTarget.History);
            viewModel.DetailMode = BrowserDetailMode.History;
        }
    }

    private void OnBlameModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        SetBlameMode(requestFocus: true);
    }

    private void SetBlameMode(bool requestFocus)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (requestFocus && viewModel.CanBlame)
        {
            RequestFocus(PendingFocusTarget.Blame);
        }

        viewModel.DetailMode = BrowserDetailMode.Blame;
    }

    private void BlameContentsLine()
    {
        if (_viewModel is { CanBlame: true } viewModel)
        {
            RequestFocus(PendingFocusTarget.Blame);
            viewModel.BlameContentsLine();
        }
    }

    private async Task OpenContentsEntryAsync(RepoTreeRow row)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        RequestFocus(PendingFocusTarget.Contents);
        await viewModel.OpenContentsEntryAsync(row);
    }

    private void OnFileActionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control anchor && _viewModel is { } viewModel)
        {
            ShowFileActionsMenu(anchor, viewModel, viewModel.CaptureFileSnapshot(), showAtPointer: false);
        }
    }

    private void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (e.Source is Visual source
            && source.FindAncestorOfType<ListBoxItem>()?.DataContext is RepoTreeRow row
            && !ReferenceEquals(viewModel.SelectedRow, row))
        {
            // The row under the pointer gets the selection, so the menu acts on what the user sees.
            viewModel.SelectedRow = row;
        }

        e.Handled = true;
        ShowFileActionsMenu(TreeList, viewModel, viewModel.CaptureFileSnapshot(), showAtPointer: true);
    }

    private void ShowFileActionsMenu(
        Control anchor,
        RepoBrowserViewModel viewModel,
        RepositoryFileSnapshot? snapshot,
        bool showAtPointer)
    {
        var flyout = new MenuFlyout();
        var actions = viewModel.FileActions;
        var session = viewModel.Session;
        var token = viewModel.LifetimeToken;
        var editorCommand = viewModel.EditorCommand;
        var workingCheck = snapshot is not null
            ? RepositoryPathSafety.CheckWorkingFile(snapshot.RepoPath, snapshot.Path)
            : WorkingFileCheck.Fail("Select a file first.");

        void AddItem(string header, Func<Task> action, string tip, string? blockedReason)
        {
            var item = new MenuItem { Header = header, IsEnabled = blockedReason is null };
            ToolTip.SetTip(item, blockedReason ?? tip);
            if (blockedReason is not null)
            {
                ToolTip.SetShowOnDisabled(item, true);
            }

            item.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, action, header);
            flyout.Items.Add(item);
        }

        var openBlocked = snapshot is null
            ? "Select a file first."
            : DisabledActionRules.OpenSnapshotBlockedReason(snapshot, viewModel.IsAvailable);
        AddItem(
            "Open",
            () => snapshot is null || actions is null
                ? Task.CompletedTask
                : actions.OpenHistoricalAsync(session, snapshot, token),
            "Save a temporary copy of the file at this commit and open it with the default app. A Git LFS file opens as its pointer file, not its content. Potentially executable files and unknown file types ask for confirmation.",
            openBlocked);
        var saveBlocked = snapshot is null
            ? "Select a file first."
            : DisabledActionRules.SaveAsBlockedReason(snapshot, viewModel.IsAvailable);
        AddItem(
            "Save as...",
            () => snapshot is null || actions is null
                ? Task.CompletedTask
                : actions.SaveAsAsync(session, snapshot, token),
            "Save the exact bytes of the file at this commit to a path you choose. A Git LFS file saves the pointer file, not its content.",
            saveBlocked);

        var editorName = PlatformText.EditorName(editorCommand);
        var editorTarget = editorName.Length > 0 ? editorName : "the editor";
        var editorBlocked = snapshot is null
            ? "Select a file first."
            : DisabledActionRules.OpenInEditorBlockedReason(snapshot, viewModel.HeadSha, workingCheck, viewModel.IsAvailable);
        AddItem(
            PlatformText.OpenInEditor(editorCommand),
            () => snapshot is null || actions is null
                ? Task.CompletedTask
                : actions.OpenInEditorAsync(session, editorCommand, snapshot, token),
            $"Open the working file in {editorTarget}, not the file at this commit. It may include uncommitted changes.",
            editorBlocked);
        var showBlocked = snapshot is null
            ? "Select a file first."
            : DisabledActionRules.WorkingFileBlockedReason(workingCheck, viewModel.IsAvailable);
        AddItem(
            PlatformText.ShowInFolder,
            () => snapshot is null || actions is null
                ? Task.CompletedTask
                : actions.ShowInFolderAsync(snapshot.RepoPath, snapshot.Path, token),
            $"Show the working file in {PlatformText.FileManager}, not the file at this commit.",
            showBlocked);
        flyout.Items.Add(new Separator());
        var isFile = snapshot is not null && snapshot.Path.Length > 0 && snapshot.Kind != TreeEntryKind.Tree;
        AddItem(
            "Copy path",
            () => snapshot is null ? Task.CompletedTask : CopyTextAsync(snapshot.Path),
            "Copy the repository-relative path of this file.",
            isFile ? null : "Select a file first.");
        AddItem(
            "Copy SHA",
            () => snapshot is null ? Task.CompletedTask : CopyTextAsync(snapshot.CommitSha),
            "Copy the full SHA of the commit shown in this window.",
            isFile && snapshot!.CommitSha.Length > 0 ? null : isFile ? "No commit is selected." : "Select a file first.");
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task CopyTextAsync(string text) =>
        await ClipboardCopy.TrySetTextAsync(this, text);

    private void OnUserPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsTreeInput(e.Source as Visual))
        {
            ++_treeFocusIntentVersion;
        }

        if (_filterClickMayContinue)
        {
            _filterClickMayContinue = false;
            if (e.ClickCount > 1 && e.Source is Visual source
                && (ReferenceEquals(source, TreeList) || source.FindAncestorOfType<ListBox>() == TreeList))
            {
                e.Handled = true;
                return;
            }
        }

        ++_filterFocusVersion;
        CancelPendingFocus();
    }

    private void OnUserKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsTreeInput(e.Source as Visual))
        {
            ++_treeFocusIntentVersion;
        }

        ++_filterFocusVersion;
        CancelPendingFocus();
    }

    private void OnWindowGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.Source is Visual source && source is not Window && !IsTreeInput(source))
        {
            ++_treeFocusIntentVersion;
        }

        if (_settingFocus || _pendingFocus == PendingFocusTarget.None)
        {
            return;
        }

        if (e.Source is Control { IsEffectivelyVisible: true } focused
            && !ReferenceEquals(focused, this)
            && !ReferenceEquals(focused, _pendingFocusOrigin))
        {
            CancelPendingFocus();
        }
    }

    private bool IsTreeInput(Visual? source) =>
        source is not null && (ReferenceEquals(source, TreeList) || source.FindAncestorOfType<ListBox>() == TreeList);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepoBrowserViewModel.Blame))
        {
            WatchBlame(_viewModel?.Blame);
        }
        else if (e.PropertyName == nameof(RepoBrowserViewModel.IsFilterActive))
        {
            OnFilterActiveChanged();
        }
        else if (e.PropertyName == nameof(RepoBrowserViewModel.FilterResults))
        {
            RestoreFilterScroll();
        }

        if (_pendingFocus == PendingFocusTarget.None)
        {
            return;
        }

        if (e.PropertyName is nameof(RepoBrowserViewModel.DetailMode)
            or nameof(RepoBrowserViewModel.IsContentsMode)
            or nameof(RepoBrowserViewModel.IsHistoryMode)
            or nameof(RepoBrowserViewModel.IsBlameMode)
            or nameof(RepoBrowserViewModel.History)
            or nameof(RepoBrowserViewModel.IsContentsLoading)
            or nameof(RepoBrowserViewModel.HasContentsLines)
            or nameof(RepoBrowserViewModel.HasContentsEntries)
            or nameof(RepoBrowserViewModel.HasContentsMessage)
            or nameof(RepoBrowserViewModel.HasContentsNotice)
            or nameof(RepoBrowserViewModel.Blame))
        {
            ScheduleFocusApply();
        }
    }

    private void WatchBlame(BlameViewModel? blame)
    {
        if (ReferenceEquals(_watchedBlame, blame))
        {
            return;
        }

        if (_watchedBlame is not null)
        {
            _watchedBlame.PropertyChanged -= OnBlamePropertyChanged;
        }

        _watchedBlame = blame;
        if (blame is not null)
        {
            blame.PropertyChanged += OnBlamePropertyChanged;
        }
    }

    private void OnBlamePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_pendingFocus == PendingFocusTarget.Blame)
        {
            ScheduleFocusApply();
        }
    }

    private void RequestFocus(PendingFocusTarget target)
    {
        _pendingFocus = target;
        _pendingFocusOrigin = FocusManager?.GetFocusedElement();
        _focusApplyAttempts = 0;
        ScheduleFocusApply();
    }

    private void CancelPendingFocus()
    {
        _pendingFocus = PendingFocusTarget.None;
        _pendingFocusOrigin = null;
        _focusApplyAttempts = 0;
    }

    private void ScheduleFocusApply()
    {
        if (_focusApplyQueued || _pendingFocus == PendingFocusTarget.None || _viewModel is null)
        {
            return;
        }

        _focusApplyQueued = true;
        Dispatcher.UIThread.Post(ApplyPendingFocus, DispatcherPriority.Loaded);
    }

    private void ApplyPendingFocus()
    {
        _focusApplyQueued = false;
        if (_pendingFocus == PendingFocusTarget.None || _viewModel is not { } viewModel)
        {
            return;
        }

        if (_pendingFocus == PendingFocusTarget.Contents)
        {
            if (!viewModel.IsContentsMode)
            {
                CancelPendingFocus();
                return;
            }

            if (viewModel.IsContentsLoading)
            {
                return;
            }

            if (!viewModel.HasSelection ||
                !(viewModel.HasContentsLines || viewModel.HasContentsEntries ||
                  viewModel.HasContentsMessage || viewModel.HasContentsNotice))
            {
                return;
            }

            if (FocusMovedByUser())
            {
                CancelPendingFocus();
                return;
            }

            _settingFocus = true;
            bool focused;
            try
            {
                focused = ContentsView.FocusContent();
            }
            finally
            {
                _settingFocus = false;
            }

            if (focused)
            {
                CancelPendingFocus();
            }
            else
            {
                RetryOrCancelFocus();
            }
        }
        else if (_pendingFocus == PendingFocusTarget.Blame)
        {
            if (!viewModel.IsBlameMode)
            {
                CancelPendingFocus();
                return;
            }

            if (viewModel.Blame is not { } blame || blame.State is BlameState.Idle or BlameState.Loading)
            {
                return;
            }

            if (FocusMovedByUser())
            {
                CancelPendingFocus();
                return;
            }

            _settingFocus = true;
            bool focused;
            try
            {
                focused = BlameHost.TryFocusContent();
            }
            finally
            {
                _settingFocus = false;
            }

            if (focused)
            {
                CancelPendingFocus();
            }
            else
            {
                RetryOrCancelFocus();
            }
        }
        else if (_pendingFocus == PendingFocusTarget.History)
        {
            if (!viewModel.IsHistoryMode)
            {
                CancelPendingFocus();
                return;
            }

            if (FocusMovedByUser())
            {
                CancelPendingFocus();
                return;
            }

            _settingFocus = true;
            bool focused;
            try
            {
                focused = HistoryView.TryFocusHistory();
            }
            finally
            {
                _settingFocus = false;
            }

            if (focused)
            {
                CancelPendingFocus();
            }
            else
            {
                RetryOrCancelFocus();
            }
        }
    }

    private bool FocusMovedByUser()
    {
        var focused = FocusManager?.GetFocusedElement() as Control;
        if (focused is null || ReferenceEquals(focused, this) || ReferenceEquals(focused, _pendingFocusOrigin))
        {
            return false;
        }

        return focused.IsEffectivelyVisible;
    }

    private void RetryOrCancelFocus()
    {
        if (++_focusApplyAttempts < 3)
        {
            ScheduleFocusApply();
        }
        else
        {
            CancelPendingFocus();
        }
    }

    private void OnRefPickerOpened(object? sender, EventArgs e)
    {
        _viewModel?.UpdatePickerRefs();
        RefInput.Focus();
    }

    private async void OnRefInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            await UiErrorBoundary.RunUiAsync(this, () => SelectRefAsync(RefInput.Text ?? string.Empty), "Browse files");
        }
    }

    private async void OnRefListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && RefList.SelectedItem is string reference)
        {
            e.Handled = true;
            await UiErrorBoundary.RunUiAsync(this, () => SelectRefAsync(reference), "Browse files");
        }
    }

    private async void OnRefListTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>()?.DataContext is string reference)
        {
            await UiErrorBoundary.RunUiAsync(this, () => SelectRefAsync(reference), "Browse files");
        }
    }

    private async Task SelectRefAsync(string reference)
    {
        if (_viewModel is { } viewModel && await viewModel.SelectInputAsync(reference))
        {
            RefPickerButton.Flyout?.Hide();
            RefPickerButton.Focus();
        }
    }

    private void OnFilterShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.P || e.KeyModifiers != Shortcuts.PlatformModifier
            || _viewModel is not { IsAvailable: true })
        {
            return;
        }

        e.Handled = true;
        CancelPendingFocus();
        FilterBox.Focus();
        FilterBox.SelectAll();
    }

    private async void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (e.Handled || _viewModel is not { } viewModel)
            {
                return;
            }

            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await ClearFilterAndFocusTreeAsync();
            }
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await ActivateFilterMatchAsync(viewModel.FilterSelectedMatch ?? viewModel.FilterResults.FirstOrDefault());
            }
            else if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None && viewModel.FilterResults.Count > 0)
            {
                e.Handled = true;
                viewModel.FilterSelectedMatch ??= viewModel.FilterResults[0];
                await FocusFilterListSelectionAsync(viewModel);
            }
        }, "Browse files");
    }

    private async void OnFilterListKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is not { } viewModel)
            {
                return;
            }

            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await ActivateFilterMatchAsync(viewModel.FilterSelectedMatch ?? viewModel.FilterResults.FirstOrDefault());
            }
            else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await ClearFilterAndFocusTreeAsync();
            }
        }, "Browse files");
    }

    private async void OnFilterResultTapped(object? sender, TappedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is not { } viewModel || !viewModel.IsFilterActive)
            {
                return;
            }

            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: RepoFileMatch match })
            {
                e.Handled = true;
                _filterClickMayContinue = true;
                await ActivateFilterMatchAsync(match);
            }
        }, "Browse files");
    }

    private async void OnFilterRetryClick(object? sender, RoutedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, () =>
        {
            _viewModel?.RetryFilter();
            return Task.CompletedTask;
        }, "Browse files");
    }

    private void OnFilterListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (!_restoringFilterScroll && FilterList.Scroll is { } scroll)
        {
            _filterScrollOffset = scroll.Offset.Y;
        }
    }

    private Task ClearFilterAndFocusTreeAsync()
    {
        if (_viewModel is not { } viewModel)
        {
            return Task.CompletedTask;
        }

        CancelPendingFocus();
        var wasActive = viewModel.IsFilterActive;
        viewModel.ClearFilter();
        if (!wasActive)
        {
            FocusTreeWithoutScrolling(viewModel);
        }

        return Task.CompletedTask;
    }

    private async Task ActivateFilterMatchAsync(RepoFileMatch? match)
    {
        if (_viewModel is not { } viewModel || match is null || !viewModel.IsFilterActive)
        {
            return;
        }

        var focusVersion = _filterFocusVersion;
        var focusOrigin = FocusManager?.GetFocusedElement();
        var generation = viewModel.CurrentSelection?.Generation;
        _suppressFilterTreeRestore = true;
        Task<bool> activation;
        try
        {
            activation = viewModel.ActivateFilterResultAsync(match);
        }
        finally
        {
            _suppressFilterTreeRestore = false;
        }

        var activated = await activation;
        if (activated && ReferenceEquals(_viewModel, viewModel))
        {
            await FocusSelectedTreeAfterActivationAsync(viewModel, focusVersion, focusOrigin, generation);
        }
    }

    private async Task FocusSelectedTreeAfterActivationAsync(
        RepoBrowserViewModel viewModel, int focusVersion, IInputElement? focusOrigin, int? generation)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        var focused = FocusManager?.GetFocusedElement();
        if (!ReferenceEquals(_viewModel, viewModel) || viewModel.IsFilterActive || focusVersion != _filterFocusVersion
            || generation is null || viewModel.CurrentSelection?.Generation != generation
            || (focused is Control { IsEffectivelyVisible: true } && !ReferenceEquals(focused, focusOrigin)
                && !TreeList.IsKeyboardFocusWithin))
        {
            return;
        }

        TreeList.UpdateLayout();
        if (viewModel.SelectedRow is { } row)
        {
            TreeList.ScrollIntoView(row);
            TreeList.UpdateLayout();
            if (TreeList.ContainerFromItem(row) is Control container && container.Focus())
            {
                return;
            }
        }

        TreeList.Focus();
    }

    private void OnFilterActiveChanged()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var active = viewModel.IsFilterActive;
        if (active == _wasFilterActive)
        {
            return;
        }

        _wasFilterActive = active;
        if (active)
        {
            _treeScrollBeforeFilter = TreeList.Scroll?.Offset.Y;
            _treeSelectionPathBeforeFilter = viewModel.SelectedRow?.Path;
            _treeRootBeforeFilter = viewModel.IsRootSelected;
            _filterScrollOffset = 0;
            _restoringFilterScroll = false;
            return;
        }

        if (!_suppressFilterTreeRestore)
        {
            RestoreTreeAfterFilter(viewModel);
        }
    }

    private void RestoreTreeAfterFilter(RepoBrowserViewModel viewModel)
    {
        var offset = _treeScrollBeforeFilter;
        var path = _treeSelectionPathBeforeFilter;
        var root = _treeRootBeforeFilter;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_viewModel, viewModel) || viewModel.IsFilterActive)
            {
                return;
            }

            TreeList.UpdateLayout();
            var sameSelection = viewModel.IsRootSelected == root
                && string.Equals(viewModel.SelectedRow?.Path, path, StringComparison.Ordinal);
            if (sameSelection && offset is { } y && TreeList.Scroll is { } scroll)
            {
                var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
                scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(y, 0, max));
                TreeList.UpdateLayout();
            }

            FocusTreeWithoutScrolling(viewModel);
            _treeScrollBeforeFilter = null;
            _treeSelectionPathBeforeFilter = null;
        }, DispatcherPriority.Loaded);
    }

    private void FocusTreeWithoutScrolling(RepoBrowserViewModel viewModel)
    {
        TreeList.UpdateLayout();
        if (viewModel.SelectedRow is { } row && TreeList.ContainerFromItem(row) is Control container &&
            container.IsEffectivelyVisible)
        {
            var point = container.TranslatePoint(default, TreeList);
            if (point is { } place && place.Y >= -1 && place.Y + container.Bounds.Height <= TreeList.Bounds.Height + 1
                && container.Focus())
            {
                return;
            }
        }

        if (TreeList.ItemCount > 0 && TreeList.ContainerFromIndex(0) is Control first && first.Focus())
        {
            return;
        }

        TreeList.Focus();
    }

    private async Task FocusFilterListSelectionAsync(RepoBrowserViewModel viewModel)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!ReferenceEquals(_viewModel, viewModel) || !viewModel.IsFilterActive)
        {
            return;
        }

        FilterList.UpdateLayout();
        if (viewModel.FilterSelectedMatch is { } match)
        {
            FilterList.ScrollIntoView(match);
            FilterList.UpdateLayout();
            if (FilterList.ContainerFromItem(match) is Control container && container.Focus())
            {
                return;
            }
        }

        FilterList.Focus();
    }

    private void RestoreFilterScroll()
    {
        if (!FilterList.IsVisible || FilterList.Scroll is null)
        {
            return;
        }

        var offset = _filterScrollOffset;
        _restoringFilterScroll = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_viewModel is not { IsFilterActive: true } || FilterList.Scroll is not { } scroll)
            {
                _restoringFilterScroll = false;
                return;
            }

            FilterList.UpdateLayout();
            var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
            scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(offset, 0, max));
            FilterList.UpdateLayout();
            _restoringFilterScroll = false;
        }, DispatcherPriority.Loaded);
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (e.Handled || _viewModel is not { } viewModel)
            {
                return;
            }

            var modifier = Shortcuts.PlatformModifier;
            if (e.Key == Key.W && e.KeyModifiers == modifier)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await RefreshAsync();
            }
            else if (e.KeyModifiers == modifier && e.Key is Key.D1 or Key.NumPad1)
            {
                e.Handled = true;
                RequestFocus(PendingFocusTarget.Contents);
                viewModel.DetailMode = BrowserDetailMode.Contents;
            }
            else if (e.KeyModifiers == modifier && e.Key is Key.D2 or Key.NumPad2)
            {
                e.Handled = true;
                RequestFocus(PendingFocusTarget.History);
                viewModel.DetailMode = BrowserDetailMode.History;
            }
            else if (e.KeyModifiers == modifier && e.Key is Key.D3 or Key.NumPad3)
            {
                e.Handled = true;
                SetBlameMode(requestFocus: true);
            }
            else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                if (viewModel.IsFilterActive
                    && (FilterBox.IsKeyboardFocusWithin || FilterList.IsKeyboardFocusWithin
                        || FocusManager?.GetFocusedElement() is not TextBox))
                {
                    e.Handled = true;
                    await ClearFilterAndFocusTreeAsync();
                }
                else if (viewModel.IsBlameMode && viewModel.Blame is { IsFindVisible: true })
                {
                    e.Handled = true;
                    BlameHost.TryCloseFind();
                }
                else if (viewModel.IsBlameMode)
                {
                    e.Handled = true;
                    RequestFocus(PendingFocusTarget.Contents);
                    viewModel.DetailMode = BrowserDetailMode.Contents;
                }
                else if (viewModel.IsContentsMode && viewModel.IsContentsFindVisible)
                {
                    e.Handled = true;
                    ContentsView.CloseFind();
                }
            }
            else if (e.Key == Key.F && e.KeyModifiers == modifier && FocusManager?.GetFocusedElement() is not TextBox)
            {
                if (viewModel.IsBlameMode && viewModel.Blame is not null)
                {
                    e.Handled = true;
                    BlameHost.OpenFind();
                }
                else if (viewModel.IsContentsMode && viewModel.HasContentsLines)
                {
                    e.Handled = true;
                    ContentsView.OpenFind();
                }
            }
        }, "Browse files");
    }

    private async Task RefreshAsync()
    {
        if (_viewModel is { } viewModel)
        {
            HistoryView.PrepareForRefresh();
            await viewModel.RefreshAsync();
        }
    }

    // Also covers a refresh that starts without F5, after an outside change of refs.
    private void OnRowsResetting()
    {
        if (_viewModel is not { } viewModel || !TreeList.IsKeyboardFocusWithin)
        {
            return;
        }

        var focusVersion = _treeFocusIntentVersion;
        TreeList.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_viewModel, viewModel) || focusVersion != _treeFocusIntentVersion
                || !IsVisible || TreeList.IsKeyboardFocusWithin)
            {
                return;
            }

            var focused = FocusManager?.GetFocusedElement() as Control;
            if (focused is not null && focused is not Window && focused.IsEffectivelyVisible)
            {
                return;
            }

            if (viewModel.SelectedRow is { } row)
            {
                TreeList.ScrollIntoView(row);
                TreeList.UpdateLayout();
                if (TreeList.ContainerFromItem(row) is Control container)
                {
                    container.Focus();
                }
            }

            if (!TreeList.IsKeyboardFocusWithin)
            {
                TreeList.Focus();
            }
        }, DispatcherPriority.Loaded);
    }

    private enum PendingFocusTarget
    {
        None,
        Contents,
        History,
        Blame,
    }
}
