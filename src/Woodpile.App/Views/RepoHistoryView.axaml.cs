using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class RepoHistoryView : UserControl
{
    private readonly Func<FileHistoryPlace?> _captureFirstVisible;
    private RepoBrowserViewModel? _viewModel;
    private FileHistoryViewModel? _history;
    private bool _syncingSelection;
    private bool _ignoreScrollFromSync;
    private int _syncScrollVersion;
    private bool _applyingScrollRestore;
    private FileHistoryScrollRestore? _pendingScrollRestore;
    private bool _scrollRestoreQueued;
    private bool _selectionSyncQueued;
    private bool _autoDiffQueued;
    private bool _hadListFocus;
    private bool _focusRestoreQueued;
    private TopLevel? _topLevel;
    private int _subscriptionVersion;

    public RepoHistoryView()
    {
        InitializeComponent();
        _captureFirstVisible = CaptureFirstVisibleEntry;
        DataContextChanged += OnDataContextChanged;
        HistoryList.AddHandler(KeyDownEvent, OnHistoryListKeyDown, RoutingStrategies.Tunnel);
        HistoryList.AddHandler(PointerWheelChangedEvent, OnHistoryListPointerWheelChanged, RoutingStrategies.Tunnel);
        HistoryList.AddHandler(ScrollViewer.ScrollChangedEvent, OnHistoryListScrollChanged);
    }

    private RepoBrowserViewModel? ViewModel => DataContext as RepoBrowserViewModel;

    private void OnDataContextChanged(object? sender, EventArgs e) =>
        Subscribe(DataContext as RepoBrowserViewModel);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(GotFocusEvent, OnTopLevelGotFocus, RoutingStrategies.Tunnel, handledEventsToo: true);
        Subscribe(DataContext as RepoBrowserViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _topLevel?.RemoveHandler(GotFocusEvent, OnTopLevelGotFocus);
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnTopLevelGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.Source is not Visual source)
        {
            return;
        }

        if (IsInside(HistoryList, source))
        {
            _hadListFocus = true;
        }
        else if (source is not Window)
        {
            _hadListFocus = false;
        }
    }

    /// <summary>Focuses the commit list, or the status area while the list has no rows.</summary>
    public bool TryFocusHistory()
    {
        if (_viewModel is not { } viewModel || !IsEffectivelyVisible)
        {
            return false;
        }

        if (viewModel.History is { Entries.Count: > 0 } history && HistoryList.ItemCount > 0)
        {
            HistoryList.UpdateLayout();
            object? selected = null;
            if (HistoryList.SelectedItems is { Count: > 0 } selectedItems)
            {
                selected = selectedItems[0];
            }

            if (selected is null
                && HistoryList.SelectedIndex is var index and >= 0
                && index < history.Entries.Count)
            {
                selected = history.Entries[index];
            }

            if (selected is not null
                && HistoryList.ContainerFromItem(selected) is Control container
                && container.Focus())
            {
                return true;
            }

            if (HistoryList.Focus())
            {
                return true;
            }
        }

        return StatusArea.Focus();
    }

    public void PrepareForRefresh() => _hadListFocus = HistoryList.IsKeyboardFocusWithin;

    public void Cleanup()
    {
        Unsubscribe();
        ClearList();
        _applyingScrollRestore = false;
    }

    private void Subscribe(RepoBrowserViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            return;
        }

        Unsubscribe();
        _viewModel = viewModel;
        if (viewModel is null)
        {
            return;
        }

        _subscriptionVersion++;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AttachHistory(viewModel.History);
    }

    private void Unsubscribe()
    {
        _subscriptionVersion++;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }

        DetachHistory();
        ClearSelectionOnly();
        _pendingScrollRestore = null;
        _scrollRestoreQueued = false;
        _selectionSyncQueued = false;
        _autoDiffQueued = false;
        _hadListFocus = false;
        _focusRestoreQueued = false;
        _ignoreScrollFromSync = false;
        _syncScrollVersion++;
    }

    private void ClearList()
    {
        ClearSelectionOnly();
        HistoryList.ItemsSource = null;
    }

    private void ClearSelectionOnly()
    {
        if (HistoryList.SelectedItems is not { Count: > 0 } items)
        {
            return;
        }

        var previous = _syncingSelection;
        _syncingSelection = true;
        try
        {
            items.Clear();
        }
        finally
        {
            _syncingSelection = previous;
        }
    }

    private void AttachHistory(FileHistoryViewModel? history)
    {
        if (ReferenceEquals(_history, history))
        {
            return;
        }

        DetachHistory();
        _history = history;
        _pendingScrollRestore = null;
        if (history is null)
        {
            return;
        }

        history.PropertyChanged += OnHistoryPropertyChanged;
        history.Entries.CollectionChanged += OnHistoryEntriesChanged;
        history.ScrollRestoreRequested += OnHistoryScrollRestoreRequested;
        history.FirstVisibleEntry = _captureFirstVisible;
        SyncSelectionFromModel();
    }

    private void DetachHistory()
    {
        var history = _history;
        _history = null;
        if (history is null)
        {
            return;
        }

        history.PropertyChanged -= OnHistoryPropertyChanged;
        history.Entries.CollectionChanged -= OnHistoryEntriesChanged;
        history.ScrollRestoreRequested -= OnHistoryScrollRestoreRequested;
        if (ReferenceEquals(history.FirstVisibleEntry, _captureFirstVisible))
        {
            history.FirstVisibleEntry = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepoBrowserViewModel.History))
        {
            AttachHistory(_viewModel?.History);
        }
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileHistoryViewModel.SelectedEntries))
        {
            SyncSelectionFromModel();
            ScheduleAutoSelectionDiff();
        }
    }

    private void ScheduleAutoSelectionDiff()
    {
        if (_autoDiffQueued || _history is not { HasPendingAutoSelectionDiff: true })
        {
            return;
        }

        _autoDiffQueued = true;
        var version = _subscriptionVersion;
        Dispatcher.UIThread.Post(() => RunAutoSelectionDiffAsync(version), DispatcherPriority.Loaded);
    }

    private async void RunAutoSelectionDiffAsync(int version)
    {
        _autoDiffQueued = false;
        if (version != _subscriptionVersion
            || _history is not { HasPendingAutoSelectionDiff: true } history
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, history.LoadPendingAutoSelectionDiffAsync, "Browse files history");
    }

    private void OnHistoryEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            ScheduleSelectionSync();
        }
        else if (e.Action == NotifyCollectionChangedAction.Add)
        {
            ScheduleListFocusRestore();
        }
    }

    private void ScheduleListFocusRestore()
    {
        if (!_hadListFocus || _focusRestoreQueued)
        {
            return;
        }

        _focusRestoreQueued = true;
        var version = _subscriptionVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                _focusRestoreQueued = false;
                if (version != _subscriptionVersion
                    || !_hadListFocus
                    || _history is not { } history
                    || !IsEffectivelyVisible
                    || HistoryList.IsKeyboardFocusWithin)
                {
                    return;
                }

                var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
                if (focused is not null
                    && focused is not Window
                    && focused.IsEffectivelyVisible
                    && !IsInside(HistoryList, focused))
                {
                    _hadListFocus = false;
                    return;
                }

                if (history.Entries.Count == 0)
                {
                    return;
                }

                HistoryList.UpdateLayout();
                var target = history.SelectedEntries.Count > 0 ? history.SelectedEntries[0] : history.Entries[0];
                if (HistoryList.ContainerFromItem(target) is Control container && container.Focus())
                {
                    return;
                }

                foreach (var realized in HistoryList.GetRealizedContainers())
                {
                    if (realized is Control { Focusable: true, IsEffectivelyVisible: true } fallback && fallback.Focus())
                    {
                        return;
                    }
                }

                HistoryList.Focus();
            },
            DispatcherPriority.Loaded);
    }

    private static bool IsInside(Visual ancestor, Visual? visual)
    {
        for (var current = visual; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private void ScheduleSelectionSync()
    {
        if (_selectionSyncQueued || _history is null)
        {
            return;
        }

        _selectionSyncQueued = true;
        var version = _subscriptionVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                _selectionSyncQueued = false;
                if (version != _subscriptionVersion || _history is null)
                {
                    return;
                }

                SyncSelectionFromModel();
            },
            DispatcherPriority.Loaded);
    }

    private void SyncSelectionFromModel()
    {
        if (_syncingSelection || _history is not { } history)
        {
            return;
        }

        var selected = history.SelectedEntries;
        if (HistoryList.SelectedItems is not { } items)
        {
            return;
        }

        if (SameSelection(items, selected))
        {
            return;
        }

        _syncingSelection = true;
        _ignoreScrollFromSync = true;
        var syncVersion = ++_syncScrollVersion;
        try
        {
            items.Clear();
            foreach (var entry in selected)
            {
                if (history.Entries.IndexOfSha(entry.Sha) >= 0 && !items.Contains(entry))
                {
                    items.Add(entry);
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (syncVersion == _syncScrollVersion)
                {
                    _ignoreScrollFromSync = false;
                }
            },
            DispatcherPriority.Loaded);
        ScheduleListFocusRestore();
    }

    private async void OnHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || _history is not { } history)
        {
            return;
        }

        var selected = new List<FileHistoryEntry>();
        if (HistoryList.SelectedItems is { } items)
        {
            foreach (var item in items)
            {
                if (item is FileHistoryEntry entry)
                {
                    selected.Add(entry);
                }
            }
        }

        if (SameEntries(selected, history.SelectedEntries))
        {
            return;
        }

        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, () => history.SetSelectionAsync(selected), "Browse files history");
    }

    private void OnHistoryDoubleTapped(object? sender, TappedEventArgs e) => e.Handled = true;

    private void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_history is not { } history || ViewModel is not { } viewModel)
        {
            return;
        }

        var entry = FindHistoryEntry(e.Source) ?? history.SelectedEntry ?? history.SelectedEntries.FirstOrDefault();
        if (entry is null)
        {
            return;
        }

        e.Handled = true;
        if (!history.SelectedEntries.Any(selected => string.Equals(selected.Sha, entry.Sha, StringComparison.Ordinal)))
        {
            App.FireAndForget(history.SetSelectionAsync([entry]), "Browse files history");
        }

        ShowHistoryEntryMenu(HistoryList, entry, viewModel, showAtPointer: true);
    }

    private static FileHistoryEntry? FindHistoryEntry(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual.DataContext is FileHistoryEntry entry)
            {
                return entry;
            }
        }

        return null;
    }

    private void ShowHistoryEntryMenu(
        Control anchor,
        FileHistoryEntry entry,
        RepoBrowserViewModel viewModel,
        bool showAtPointer)
    {
        if (viewModel.CaptureHistoryEntryRequest(entry) is not { } request)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var item = new MenuItem { Header = "Browse files at this commit" };
        item.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
            {
                await UiErrorBoundary.RunUiAsync(
                    owner,
                    () => viewModel.OpenInNewWindowAsync(request),
                    "Browse files");
            }
        };
        flyout.Items.Add(item);
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    private async void OnHistoryListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            return;
        }

        if (IsContextMenuKey(e))
        {
            e.Handled = true;
            if (_history?.SelectedEntry is { } entry && ViewModel is { } viewModel)
            {
                ShowHistoryEntryMenu(HistoryList, entry, viewModel, showAtPointer: false);
            }

            return;
        }

        if (e.Key is Key.PageUp or Key.PageDown
            && e.KeyModifiers == KeyModifiers.None
            && _history is { Entries.Count: > 0 } history
            && TopLevel.GetTopLevel(this) is Window owner)
        {
            e.Handled = true;
            await UiErrorBoundary.RunUiAsync(owner, () => MoveSelectionByPageAsync(history, e.Key == Key.PageDown), "Browse files history");
            return;
        }

        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            _history?.NotifyUserScrolled();
        }
    }

    private async Task MoveSelectionByPageAsync(FileHistoryViewModel history, bool down)
    {
        var current = history.SelectedEntries.Count > 0
            ? history.Entries.IndexOfSha(history.SelectedEntries[0].Sha)
            : -1;
        if (current < 0)
        {
            current = Math.Clamp(HistoryList.SelectedIndex, 0, history.Entries.Count - 1);
        }

        var visible = 0;
        foreach (var container in HistoryList.GetRealizedContainers())
        {
            if (container is { IsVisible: true, Bounds.Height: > 0 })
            {
                visible++;
            }
        }

        var page = Math.Max(1, visible - 1);
        var next = Math.Clamp(current + (down ? page : -page), 0, history.Entries.Count - 1);
        if (next == current)
        {
            return;
        }

        var keepFocus = HistoryList.IsKeyboardFocusWithin;
        var entry = history.Entries[next];
        var selection = history.SetSelectionAsync([entry]);
        RevealEntry(entry, keepFocus);
        await selection;
    }

    private void RevealEntry(FileHistoryEntry entry, bool keepFocus)
    {
        HistoryList.ScrollIntoView(entry);
        HistoryList.UpdateLayout();
        if (keepFocus
            && HistoryList.ContainerFromItem(entry) is Control { Focusable: true } targetContainer
            && !targetContainer.IsFocused)
        {
            targetContainer.Focus();
        }
    }

    private void OnHistoryListPointerWheelChanged(object? sender, PointerWheelEventArgs e) =>
        _history?.NotifyUserScrolled();

    private void OnHistoryListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_applyingScrollRestore || _ignoreScrollFromSync || e.OffsetDelta.Y == 0 || e.ExtentDelta.Y != 0)
        {
            return;
        }

        _history?.NotifyUserScrolled();
    }

    private void OnHistoryScrollRestoreRequested(object? sender, FileHistoryScrollRestore request)
    {
        if (!ReferenceEquals(sender, _history))
        {
            return;
        }

        _pendingScrollRestore = request;
        if (_scrollRestoreQueued)
        {
            return;
        }

        _scrollRestoreQueued = true;
        var version = _subscriptionVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                _scrollRestoreQueued = false;
                var pending = _pendingScrollRestore;
                _pendingScrollRestore = null;
                if (pending is null || version != _subscriptionVersion || _history is not { } history)
                {
                    return;
                }

                if (!IsEffectivelyVisible || !history.IsCurrentScrollRestore(pending))
                {
                    return;
                }

                ApplyScrollRestore(history, pending);
            },
            DispatcherPriority.Loaded);
    }

    private void ApplyScrollRestore(FileHistoryViewModel history, FileHistoryScrollRestore request)
    {
        if (HistoryList.Scroll is not { } scroll || history.Entries.Count == 0)
        {
            return;
        }

        var target = request.Target;
        var index = history.Entries.IndexOfSha(target.Sha);
        if (index < 0)
        {
            if (!request.IsNearest)
            {
                return;
            }

            index = Math.Clamp(target.Index, 0, history.Entries.Count - 1);
        }

        var wantedTop = request.IsNearest ? 0 : target.Offset;
        _applyingScrollRestore = true;
        try
        {
            HistoryList.UpdateLayout();
            HistoryList.ScrollIntoView(index);
            HistoryList.UpdateLayout();
            for (var pass = 0; pass < 3; pass++)
            {
                if (HistoryList.ContainerFromIndex(index)?.TranslatePoint(default, HistoryList) is not { } point)
                {
                    HistoryList.ScrollIntoView(index);
                    HistoryList.UpdateLayout();
                    continue;
                }

                var delta = point.Y - wantedTop;
                if (Math.Abs(delta) <= 0.5)
                {
                    break;
                }

                var maxOffset = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
                var next = Math.Clamp(scroll.Offset.Y + delta, 0, maxOffset);
                if (Math.Abs(next - scroll.Offset.Y) <= 0.5)
                {
                    break;
                }

                scroll.Offset = new Vector(scroll.Offset.X, next);
                HistoryList.UpdateLayout();
            }
        }
        finally
        {
            _applyingScrollRestore = false;
        }

        ScheduleListFocusRestore();
    }

    private FileHistoryPlace? CaptureFirstVisibleEntry()
    {
        if (_history is not { } history
            || HistoryList.ItemsSource is not FileHistoryEntriesSource source
            || source.Count == 0
            || HistoryList.Scroll is not { } scroll)
        {
            return null;
        }

        if (scroll.Offset.Y <= 0)
        {
            return new FileHistoryPlace(source[0].Sha, 0, 0);
        }

        FileHistoryPlace? first = null;
        var bestY = double.MaxValue;
        foreach (var container in HistoryList.GetRealizedContainers())
        {
            if (container is { IsVisible: true, DataContext: FileHistoryEntry entry }
                && container.TranslatePoint(default, HistoryList) is { } point
                && point.Y + container.Bounds.Height > 0.5
                && point.Y < bestY)
            {
                var index = source.IndexOfSha(entry.Sha);
                if (index < 0)
                {
                    continue;
                }

                bestY = point.Y;
                first = new FileHistoryPlace(entry.Sha, point.Y, index);
            }
        }

        return first;
    }

    private static bool SameSelection(IList items, IReadOnlyList<FileHistoryEntry> selected)
    {
        if (items.Count != selected.Count)
        {
            return false;
        }

        var shas = new HashSet<string>(selected.Select(entry => entry.Sha), StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is not FileHistoryEntry entry || !shas.Contains(entry.Sha))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameEntries(IReadOnlyList<FileHistoryEntry> left, IReadOnlyList<FileHistoryEntry> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        var shas = new HashSet<string>(left.Select(entry => entry.Sha), StringComparer.Ordinal);
        return right.All(entry => shas.Contains(entry.Sha));
    }

    private async void OnRetryClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || _history is not { } history)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, history.RetryAsync, "Browse files history");
    }

    private async void OnSelectFirstClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || _history is not { } history)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, history.SelectFirstAsync, "Browse files history");
    }

    private async void OnReturnToHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || _history is not { } history)
        {
            return;
        }

        var returnButton = sender as Button;
        await UiErrorBoundary.RunUiAsync(
            owner,
            async () =>
            {
                // The history restores its selection and scroll synchronously before the diff loads.
                var restore = history.ReturnToHistoryAsync();
                if (ShouldKeepHistoryFocus(history, returnButton))
                {
                    TryFocusHistory();
                }

                await restore;
                if (ShouldKeepHistoryFocus(history, returnButton))
                {
                    TryFocusHistory();
                }
            },
            "Browse files history");
    }

    private bool ShouldKeepHistoryFocus(FileHistoryViewModel history, Button? returnButton)
    {
        if (!ReferenceEquals(_history, history)
            || !IsEffectivelyVisible
            || ViewModel is not { IsHistoryMode: true })
        {
            return false;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is null or Window)
        {
            return true;
        }

        if (focused is not Visual visual)
        {
            return false;
        }

        return ReferenceEquals(focused, this)
            || ReferenceEquals(focused, StatusArea)
            || IsInside(HistoryList, visual)
            || (returnButton is not null && ReferenceEquals(focused, returnButton));
    }

    private async void OnOptimizeClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || ViewModel is not { } viewModel)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, viewModel.OptimizeHistoryAsync, "Browse files history");
    }
}
