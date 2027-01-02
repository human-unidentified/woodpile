using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The content of the sidebar: working copy, branches, worktrees, remotes, tags, stashes and submodules.</summary>
public sealed partial class SidebarView : Border
{
    private readonly DispatcherTimer _branchClickTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private BranchItem? _pendingBranchClick;
    private RepoTabViewModel? _pendingBranchTab;
    private double _pendingSidebarScrollOffset;
    private bool _restoreSidebarScroll;
    private bool _sidebarReady;
    private readonly ConditionalWeakTable<RepoTabViewModel, SidebarFilterPlace> _sidebarFilterPlaces = [];
    private readonly ConditionalWeakTable<RepoTabViewModel, SidebarFilterPendingPlace> _sidebarFilterPending = [];
    private readonly ConditionalWeakTable<RepoTabViewModel, object> _sidebarFilterTabs = [];
    private bool _syncingSidebarSelection;
    private bool _restoringSidebarSelection;
    private Vector _sidebarRowsOffset;
    private readonly List<(ListBox List, string? Selected, string? Focused)> _sidebarRowKeys = [];

    public SidebarView()
    {
        InitializeComponent();
        _branchClickTimer.OnTick(OnBranchClickTimerTick);
        AddHandler(InputElement.KeyDownEvent, OnSidebarKeyDown, RoutingStrategies.Tunnel);
        ToolTip.SetTip(SidebarPinButton, "Toggle sidebar pin. Shortcut: Ctrl+B");
        SidebarScrollViewer.LayoutUpdated += (_, _) => TryRestoreSidebarScroll();
    }

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal void SetUpdateAllGesture(KeyGesture? updateAll) => UpdateAllFlyoutItem.InputGesture = updateAll;

    internal void SetStartupScrollOffset(double offset)
    {
        _pendingSidebarScrollOffset = Math.Max(0, offset);
        _restoreSidebarScroll = _pendingSidebarScrollOffset > 0;
    }

    // The scroll position can be restored only after the window is open.
    internal void RestoreStartupScroll()
    {
        _sidebarReady = true;
        TryRestoreSidebarScroll();
        Dispatcher.UIThread.Post(TryRestoreSidebarScroll);
    }

    private void OnSidebarPinClick(object? sender, RoutedEventArgs e) => Owner.OnSidebarPinClick(sender, e);

    private void OnShowChangesClick(object? sender, RoutedEventArgs e) => Owner.OnShowChangesClick(sender, e);

    private void OnShowHistoryClick(object? sender, RoutedEventArgs e) => Owner.OnShowHistoryClick(sender, e);

    private void OnBranchContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnBranchContextRequested(sender, e);

    private void OnRemoteBranchDoubleTapped(object? sender, TappedEventArgs e) => Owner.OnRemoteBranchDoubleTapped(sender, e);

    private void OnUpdateAllClick(object? sender, RoutedEventArgs e) => Owner.OnUpdateAllClick(sender, e);

    private void OnWorktreeClick(object? sender, RoutedEventArgs e) => Owner.OnWorktreeClick(sender, e);

    private void OnWorktreeContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnWorktreeContextRequested(sender, e);

    private void OnCreateWorktreeClick(object? sender, RoutedEventArgs e) => Owner.OnCreateWorktreeClick(sender, e);

    private void OnPruneWorktreesClick(object? sender, RoutedEventArgs e) => Owner.OnPruneWorktreesClick(sender, e);

    private void OnStashEntryClick(object? sender, RoutedEventArgs e) => Owner.OnStashEntryClick(sender, e);

    private void OnStashContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnStashContextRequested(sender, e);

    private void OnSubmoduleDoubleTapped(object? sender, TappedEventArgs e) => Owner.OnSubmoduleDoubleTapped(sender, e);

    private void OnSubmoduleContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnSubmoduleContextRequested(sender, e);

    private void TryRestoreSidebarScroll()
    {
        if (!_sidebarReady || !_restoreSidebarScroll || !IsVisible)
        {
            return;
        }

        if (SidebarScrollViewer.Extent.Height <= 0 || SidebarScrollViewer.Viewport.Height <= 0)
        {
            return;
        }

        // The first row update puts its own old offset back, so restore only after it.
        if (DataContext is MainWindowViewModel { ActiveTab.HasSidebarRows: false })
        {
            return;
        }

        var maxOffset = Math.Max(0, SidebarScrollViewer.Extent.Height - SidebarScrollViewer.Viewport.Height);
        var offset = Math.Min(_pendingSidebarScrollOffset, maxOffset);
        _restoreSidebarScroll = false;
        SidebarScrollViewer.Offset = new Vector(0, offset);
    }

    private void OnSidebarSectionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not Button { Tag: string section })
        {
            return;
        }

        var offset = SidebarScrollViewer.Offset;
        switch (section)
        {
            case "WorkingCopy":
                viewModel.SidebarWorkingCopyExpanded = !viewModel.SidebarWorkingCopyExpanded;
                break;
            case "Branches":
                viewModel.SidebarBranchesExpanded = !viewModel.SidebarBranchesExpanded;
                break;
            case "Worktrees":
                viewModel.SidebarWorktreesExpanded = !viewModel.SidebarWorktreesExpanded;
                break;
            case "Remotes":
                viewModel.SidebarRemotesExpanded = !viewModel.SidebarRemotesExpanded;
                break;
            case "Tags":
                viewModel.SidebarTagsExpanded = !viewModel.SidebarTagsExpanded;
                break;
            case "Stash":
                viewModel.SidebarStashExpanded = !viewModel.SidebarStashExpanded;
                break;
            case "Submodules":
                viewModel.SidebarSubmodulesExpanded = !viewModel.SidebarSubmodulesExpanded;
                break;
        }

        // The scroll viewer takes a row of the new list as its anchor before the list has its place.
        SidebarScrollViewer.UpdateLayout();
        SidebarScrollViewer.Offset = offset;
    }

    private void OnSidebarFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && sender is TextBox box)
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                tab.SidebarFilter = string.Empty;
            }

            box.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void OnSidebarChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SidebarFolderRow folder } control
            && DataContext is MainWindowViewModel { ActiveTab: { } tab }
            && MainWindow.FindVisualAncestor<ListBox>(control) is { } list)
        {
            e.Handled = true;
            ToggleSidebarFolder(tab, list, folder);
        }
    }

    private void OnSidebarFolderDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: SidebarFolderRow folder } control
            || TreeChevron.IsSourceOf(e)
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            || MainWindow.FindVisualAncestor<ListBox>(control) is not { } list)
        {
            return;
        }

        e.Handled = true;
        ToggleSidebarFolder(tab, list, folder);
    }

    private void OnSidebarFolderContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: SidebarFolderRow folder } control
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            || MainWindow.FindVisualAncestor<ListBoxItem>(control) is not { } row
            || MainWindow.FindVisualAncestor<ListBox>(row) is not { } list)
        {
            return;
        }

        e.Handled = true;
        CancelPendingBranchClick();
        SelectAndFocusListRow(row, NavigationMethod.Pointer);
        ShowSidebarFolderMenu(row, tab, list, folder, showAtPointer: true);
    }

    private void ShowSidebarFolderMenu(
        Control anchor,
        RepoTabViewModel tab,
        ListBox list,
        SidebarFolderRow folder,
        bool showAtPointer)
    {
        var (allExpanded, allCollapsed) = tab.SidebarFolderExpansion(folder);
        var flyout = new MenuFlyout();

        void Add(string header, bool expand, string? blockedReason)
        {
            var item = new MenuItem { Header = header, IsEnabled = blockedReason is null };
            MainWindow.SetDisabledHint(item, blockedReason);
            item.Click += (_, _) => SetSidebarFolderTree(tab, list, folder, expand);
            flyout.Items.Add(item);
        }

        Add("Expand all", true, DisabledActionRules.ExpandAllBlockedReason(allExpanded));
        Add("Collapse all", false, DisabledActionRules.CollapseAllBlockedReason(allCollapsed));
        flyout.ShowAt(anchor, showAtPointer);
    }

    private void SetSidebarFolderTree(RepoTabViewModel tab, ListBox list, SidebarFolderRow folder, bool expand)
    {
        tab.SetSidebarFolderTree(folder, expand);
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows || rows.IndexOfKey(folder.Key) is not (var index and >= 0))
        {
            return;
        }

        // The selected row can be gone with the old rows, so the folder takes the selection and the focus.
        list.SelectedIndex = index;
        list.UpdateLayout();
        list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
    }

    private void OnSidebarRefContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (MainWindow.IsWithin(sender as Control, RemoteBranchesList))
        {
            Owner.OnRemoteBranchContextRequested(sender, e);
        }
        else if (MainWindow.IsWithin(sender as Control, TagsList))
        {
            Owner.OnTagContextRequested(sender, e);
        }
    }

    private void OnSidebarRefTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SidebarRefItem item } control)
        {
            App.FireAndForget(OpenSidebarRefAsync(control, item), "Open commit");
        }
    }

    private async Task OpenSidebarRefAsync(Control? control, SidebarRefItem item)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (string.IsNullOrEmpty(item.Sha)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (control is not null && MainWindow.FindVisualAncestor<ListBoxItem>(control) is { } listItem)
            {
                SelectAndFocusListRow(listItem, NavigationMethod.Pointer);
            }

            await tab.SelectCommitByShaAsync(item.Sha);
        }, "Open commit");
    }

    private void ToggleSidebarFolder(RepoTabViewModel tab, ListBox list, SidebarFolderRow folder)
    {
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows)
        {
            return;
        }

        var index = rows.IndexOfKey(folder.Key);
        var focusWasInList = Owner.IsFocusInside(list);
        var hidesSelection = folder.IsExpanded
            && index >= 0
            && list.SelectedIndex > index
            && list.SelectedIndex <= index + rows.CountBelow(index);
        tab.ToggleSidebarFolder(folder);
        if (hidesSelection)
        {
            list.SelectedItem = folder;
        }

        list.UpdateLayout();
        if (focusWasInList && (hidesSelection || !Owner.IsFocusInside(list)))
        {
            list.ContainerFromItem(folder)?.Focus(NavigationMethod.Directional);
        }
    }

    private void HandleSidebarExpandKey(RepoTabViewModel tab, ListBox list, ListBoxItem row, Key key)
    {
        var index = list.IndexFromContainer(row);
        if (index < 0 || list.ItemsSource is not TreeRowsSource<ITreeRow> rows)
        {
            return;
        }

        var (action, target) = TreeKeys.ActionFor(rows, rows.RowAt(index), key);
        if (action == TreeKeyAction.Select)
        {
            _ = FocusRefListRow(list, rows.IndexOf(target));
        }
        else if (action != TreeKeyAction.None)
        {
            ToggleSidebarFolder(tab, list, (SidebarFolderRow)target);
        }
    }

    private void OnSidebarListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSidebarSelection || sender is not ListBox list)
        {
            return;
        }

        // A null selection here means the row was dropped, e.g. by a rebuild: RecordSelectedDuringFilter forgets it,
        // except while clearing (see there). Nulls from the restore in OnActiveTabSidebarRowsChanged are under _restoringSidebarSelection,
        // nulls from clearing the other lists are under _syncingSidebarSelection above,
        // and a tab switch already gave the list the other tab's rows (see RecordSelectedDuringFilter).
        if (!_restoringSidebarSelection)
        {
            RecordSelectedDuringFilter(list, (list.SelectedItem as ITreeRow)?.Key);
        }

        if (list.SelectedItem is null)
        {
            return;
        }

        _syncingSidebarSelection = true;
        try
        {
            foreach (var other in SidebarRefLists)
            {
                if (!ReferenceEquals(other, list))
                {
                    other.SelectedItem = null;
                }
            }
        }
        finally
        {
            _syncingSidebarSelection = false;
        }
    }

    private (ListBox List, string Key, double Y)? _sidebarAnchor;

    internal (ListBox List, string Key, double Y)? FirstVisibleSidebarRow()
    {
        foreach (var list in SidebarRefLists.Where(list => list.IsEffectivelyVisible))
        {
            var first = list.GetRealizedContainers()
                .Where(row => row.IsVisible)
                .Select(row => (Row: row, Y: row.TranslatePoint(default, SidebarScrollViewer)?.Y ?? -1))
                .Where(row => row.Y >= 0 && row.Y < SidebarScrollViewer.Viewport.Height)
                .OrderBy(row => row.Y)
                .FirstOrDefault();
            if (first.Row?.DataContext is ITreeRow { Key: var key })
            {
                return (list, key, first.Y);
            }
        }

        return null;
    }

    internal void OnActiveTabSidebarRowsChanging()
    {
        _sidebarAnchor = SidebarScrollViewer.Offset.Y > 0 ? FirstVisibleSidebarRow() : null;
        _sidebarRowKeys.Clear();
        _sidebarRowsOffset = SidebarScrollViewer.Offset;
        var focused = FindSidebarRow(Owner.GetFocusedControl()) as ListBoxItem;
        foreach (var list in SidebarRefLists)
        {
            var selected = (list.SelectedItem as ITreeRow)?.Key;
            var withFocus = focused is not null && MainWindow.IsWithin(focused, list) ? (focused.DataContext as ITreeRow)?.Key : null;
            _sidebarRowKeys.Add((list, selected, withFocus));
        }
    }

    internal void OnActiveTabSidebarRowsChanged()
    {
        // Restoring the selection here is not a selection during a filter.
        _restoringSidebarSelection = true;
        try
        {
            RestoreSidebarRowsAfterChange();
        }
        finally
        {
            _restoringSidebarSelection = false;
        }
    }

    private void RestoreSidebarRowsAfterChange()
    {
        foreach (var (list, selected, withFocus) in _sidebarRowKeys)
        {
            if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows)
            {
                continue;
            }

            if (selected is not null && rows.IndexOfKey(selected) is var selectedIndex and >= 0)
            {
                list.SelectedIndex = selectedIndex;
            }

            var focused = Owner.GetFocusedControl();
            if (withFocus is null
                || rows.IndexOfKey(withFocus) is not (var index and >= 0)
                || !(focused is null || ReferenceEquals(focused, Owner) || MainWindow.IsWithin(focused, list)))
            {
                continue;
            }

            list.UpdateLayout();
            if (list.ContainerFromIndex(index) is null)
            {
                list.ScrollIntoView(index);
                list.UpdateLayout();
            }

            list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
            list.UpdateLayout();
        }

        RestoreSidebarPlace(_sidebarRowsOffset, _sidebarAnchor);
        _sidebarRowKeys.Clear();
    }

    internal void RestoreSidebarPlace(Vector offset, (ListBox List, string Key, double Y)? firstVisible)
    {
        SidebarScrollViewer.UpdateLayout();
        SidebarScrollViewer.Offset = offset;
        if (firstVisible is { } anchor
            && anchor.List.ItemsSource is TreeRowsSource<ITreeRow> anchorRows
            && anchorRows.IndexOfKey(anchor.Key) is var anchorIndex and >= 0)
        {
            SidebarScrollViewer.UpdateLayout();
            if (anchor.List.ContainerFromIndex(anchorIndex) is null)
            {
                anchor.List.ScrollIntoView(anchorIndex);
                SidebarScrollViewer.UpdateLayout();
            }

            if (anchor.List.ContainerFromIndex(anchorIndex)?.TranslatePoint(default, SidebarScrollViewer) is { } point)
            {
                SidebarScrollViewer.Offset = new Vector(0, SidebarScrollViewer.Offset.Y + point.Y - anchor.Y);
                SidebarScrollViewer.UpdateLayout();
            }
        }
    }

    // For the lifetime of a tab: a filter change can finish while another tab is active.
    // Capturing and dropping the place is memory only; scroll effects below check the active tab.
    internal void SubscribeSidebarFilterPlace(RepoTabViewModel tab)
    {
        if (_sidebarFilterTabs.TryGetValue(tab, out _))
        {
            return;
        }

        Action<string> changing = filter => OnTabSidebarFilterChanging(tab, filter);
        Action<string> applied = filter => OnTabSidebarFilterApplied(tab, filter);
        Action rowsChanged = () => InvalidateMissingSidebarSelection(tab);
        tab.SidebarFilterChanging += changing;
        tab.SidebarFilterApplied += applied;
        tab.SidebarRowsChanged += rowsChanged;
        tab.Closed += () =>
        {
            tab.SidebarFilterChanging -= changing;
            tab.SidebarFilterApplied -= applied;
            tab.SidebarRowsChanged -= rowsChanged;
            _sidebarFilterTabs.Remove(tab);
            _sidebarFilterPlaces.Remove(tab);
            _sidebarFilterPending.Remove(tab);
        };
        _sidebarFilterTabs.AddOrUpdate(tab, new object());
    }

    // The rows still show the old filter here, so the place in them can still be read.
    private void OnTabSidebarFilterChanging(RepoTabViewModel tab, string newFilter)
    {
        if (newFilter.Length == 0)
        {
            // The rebuild after this can drop the selection only because the unfiltered tree hides the row.
            if (_sidebarFilterPlaces.TryGetValue(tab, out var clearing))
            {
                clearing.Clearing = true;
            }

            return;
        }

        if (_sidebarFilterPlaces.TryGetValue(tab, out var existing))
        {
            existing.Clearing = false;
            return;
        }

        if (ReferenceEquals(Owner.SyncedTab, tab))
        {
            _sidebarFilterPlaces.AddOrUpdate(
                tab,
                new SidebarFilterPlace(
                    SidebarScrollViewer.Offset,
                    SidebarScrollViewer.Offset.Y > 0 ? FirstVisibleSidebarRow() : null));
            return;
        }

        // The lists show another tab, so the place cannot be read from them.
        // The place saved when the window left this tab is the place before the filter.
        _sidebarFilterPlaces.AddOrUpdate(
            tab,
            Owner.SavedPlaceOf(tab) is { } saved
                ? new SidebarFilterPlace(new Vector(0, saved.SidebarOffset), saved.Sidebar)
                : new SidebarFilterPlace(default, null));
    }

    private void OnTabSidebarFilterApplied(RepoTabViewModel tab, string appliedFilter)
    {
        if (appliedFilter.Length > 0)
        {
            if (ReferenceEquals(Owner.SyncedTab, tab))
            {
                _sidebarFilterPending.Remove(tab);
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(Owner.SyncedTab, tab))
                    {
                        SidebarScrollViewer.Offset = new Vector(0, 0);
                    }
                });
            }
            else
            {
                // No scroll effect while inactive; the revisit shows the filtered rows at the top.
                _sidebarFilterPending.AddOrUpdate(tab, new SidebarFilterPendingPlace(null));
            }

            return;
        }

        _sidebarFilterPlaces.TryGetValue(tab, out var place);
        _sidebarFilterPlaces.Remove(tab);
        if (!ReferenceEquals(Owner.SyncedTab, tab))
        {
            // Keep the outcome for the return to this tab instead of dropping it.
            if (place is not null)
            {
                _sidebarFilterPending.AddOrUpdate(tab, new SidebarFilterPendingPlace(place));
            }

            return;
        }

        _sidebarFilterPending.Remove(tab);
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(Owner.SyncedTab, tab))
            {
                return;
            }

            if (place?.SelectedDuringFilter is { } selected
                && RevealSidebarRow(tab, selected.List, selected.Key))
            {
                return;
            }

            if (place is not null)
            {
                RestoreSidebarPlace(place.Offset, place.FirstVisible);
            }
            else
            {
                SidebarScrollViewer.Offset = new Vector(0, 0);
            }
        });
    }

    // A null key forgets the recorded row: a rebuild that still filters dropped it because it no longer matches.
    // While Clearing, the same drop only hides the row in the unfiltered tree (a collapsed folder) and the
    // reveal on clear expands it, so the recorded row stays. The source check keeps a tab switch
    // (the list already shows the other tab's rows) from forgetting this tab's recorded row.
    private void RecordSelectedDuringFilter(ListBox list, string? key)
    {
        if (Owner.SyncedTab is { } tab
            && _sidebarFilterPlaces.TryGetValue(tab, out var place)
            && ReferenceEquals(list.ItemsSource, SidebarSourceOf(tab, list)))
        {
            place.SelectedDuringFilter = key is null
                ? place.Clearing ? place.SelectedDuringFilter : null
                : (list, key);
        }
    }

    private object? SidebarSourceOf(RepoTabViewModel tab, ListBox list) =>
        ReferenceEquals(list, LocalBranchesList) ? tab.Branches
        : ReferenceEquals(list, RemoteBranchesList) ? tab.RemoteBranches
        : ReferenceEquals(list, TagsList) ? tab.Tags
        : null;

    private void InvalidateMissingSidebarSelection(RepoTabViewModel tab)
    {
        if (_sidebarFilterPlaces.TryGetValue(tab, out var place)
            && !place.Clearing
            && place.SelectedDuringFilter is { } selected
            && SidebarSourceOf(tab, selected.List) is TreeRowsSource<ITreeRow> rows
            && rows.IndexOfKey(selected.Key) < 0)
        {
            place.SelectedDuringFilter = null;
        }
    }

    // An outcome that finished while the tab was inactive: a place is null for a scroll to the top.
    internal void ApplyPendingSidebarFilterPlace(RepoTabViewModel tab)
    {
        if (!_sidebarFilterPending.TryGetValue(tab, out var pending))
        {
            return;
        }

        _sidebarFilterPending.Remove(tab);
        if (pending.Place is { } place)
        {
            // A filter typed before this posted activation ran owns the place now.
            if (tab.SidebarFilter.Trim().Length > 0)
            {
                return;
            }

            if (place.SelectedDuringFilter is { } selected
                && RevealSidebarRow(tab, selected.List, selected.Key))
            {
                return;
            }

            RestoreSidebarPlace(place.Offset, place.FirstVisible);
        }
        else
        {
            SidebarScrollViewer.Offset = new Vector(0, 0);
        }
    }

    private bool RevealSidebarRow(RepoTabViewModel tab, ListBox list, string key)
    {
        ExpandSidebarRowAncestors(tab, list, key);
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows
            || rows.IndexOfKey(key) is not (var index and >= 0))
        {
            return false;
        }

        list.SelectedIndex = index;
        list.ScrollIntoView(index);
        SidebarScrollViewer.UpdateLayout();
        list.ContainerFromIndex(index)?.BringIntoView();
        SidebarScrollViewer.UpdateLayout();
        return true;
    }

    // A match can sit in a folder that the unfiltered tree shows collapsed.
    private void ExpandSidebarRowAncestors(RepoTabViewModel tab, ListBox list, string key)
    {
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows)
        {
            return;
        }

        var name = key.StartsWith("leaf:", StringComparison.Ordinal)
            ? key["leaf:".Length..]
            : key[(key.IndexOf('/') + 1)..];
        var section = ReferenceEquals(list, LocalBranchesList) ? RefTreeSection.Heads
            : ReferenceEquals(list, RemoteBranchesList) ? RefTreeSection.Remotes
            : RefTreeSection.Tags;
        foreach (var folderKey in RefTreeBuilder.FolderKeysOf(name, section))
        {
            if (rows.IndexOfKey(folderKey.Format()) is var index and >= 0
                && rows.RowAt(index) is SidebarFolderRow folder
                && !folder.IsExpanded)
            {
                ToggleSidebarFolder(tab, list, folder);
            }
        }
    }

    // The outcome of a filter change that finished on an inactive tab, applied on the next activation.
    // A null place means the filtered rows at the top, as a first filter application does when active.
    private sealed class SidebarFilterPendingPlace(SidebarFilterPlace? place)
    {
        public SidebarFilterPlace? Place { get; } = place;
    }

    // The place before a filter, for one tab. SelectedDuringFilter is set on a selection in the filter.
    private sealed class SidebarFilterPlace(
        Vector offset,
        (ListBox List, string Key, double Y)? firstVisible)
    {
        public Vector Offset { get; } = offset;

        public (ListBox List, string Key, double Y)? FirstVisible { get; } = firstVisible;

        public (ListBox List, string Key)? SelectedDuringFilter { get; set; }

        // Set while the clear rebuild runs: dropping the selection then must not forget the recorded row.
        public bool Clearing { get; set; }
    }

    private ListBox[] SidebarRefLists => [LocalBranchesList, RemoteBranchesList, TagsList];

    private ListBoxItem? FocusRefListRow(ListBox list, int index)
    {
        list.SelectedIndex = index;
        list.ScrollIntoView(index);
        if (list.ContainerFromIndex(index) is null)
        {
            list.UpdateLayout();
        }

        if (list.ContainerFromIndex(index) is not ListBoxItem container)
        {
            return null;
        }

        SelectAndFocusListRow(container, NavigationMethod.Directional);
        return container;
    }

    private void CancelPendingBranchClick()
    {
        _branchClickTimer.Stop();
        _pendingBranchClick = null;
        _pendingBranchTab = null;
    }

    private void OnBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || sender is not Button { DataContext: BranchItem branch } button
            || string.IsNullOrEmpty(branch.Name))
        {
            return;
        }

        if (MainWindow.FindVisualAncestor<ListBoxItem>(button) is { } listItem)
        {
            SelectAndFocusListRow(listItem, NavigationMethod.Pointer);
        }

        _pendingBranchClick = branch;
        _pendingBranchTab = tab;
        _branchClickTimer.Stop();
        _branchClickTimer.Start();
    }

    private async void OnBranchClickTimerTick()
    {
        await Owner.RunUiAsync(async () =>
        {
            _branchClickTimer.Stop();
            var branch = _pendingBranchClick;
            var tab = _pendingBranchTab;
            _pendingBranchClick = null;
            _pendingBranchTab = null;
            if (branch is null
                || tab is null
                || DataContext is not MainWindowViewModel viewModel
                || !ReferenceEquals(viewModel.ActiveTab, tab)
                || !viewModel.Tabs.Contains(tab))
            {
                return;
            }

            await FocusBranchFromListAsync(tab, branch);
        }, "Open branch");
    }

    private async void OnBranchDoubleTapped(object? sender, TappedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            CancelPendingBranchClick();
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Button { DataContext: BranchItem branch }
                || string.IsNullOrEmpty(branch.Name))
            {
                return;
            }

            e.Handled = true;
            await ActivateBranchAsync(viewModel, tab, branch);
        }, "Branch");
    }

    private async Task ActivateBranchAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, BranchItem branch)
    {
        if (branch.IsCurrent)
        {
            await tab.FocusBranchAsync(branch.Name);
            return;
        }

        if (branch.Worktree is { } worktree)
        {
            await viewModel.OpenBranchWorktreeAsync(worktree);
            return;
        }

        await Owner.RunProgressCommandAsync(tab, ProgressTitle.For("Checkout"), (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token));
    }
}
