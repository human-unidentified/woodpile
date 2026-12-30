using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void TryRestoreSidebarScroll()
    {
        if (!_sidebarReady || !_restoreSidebarScroll || !SidebarBorder.IsVisible)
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

    private void OnMenuSidebarClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string mode } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchSidebarMode(viewModel, SidebarModeText.Parse(mode));
        }
    }

    private void SwitchSidebarMode(MainWindowViewModel viewModel, SidebarMode mode)
    {
        CapturePinnedSidebarWidth(viewModel, SidebarBorder);
        viewModel.SetSidebarMode(mode);
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarPinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.SidebarMode == SidebarMode.Pinned ? SidebarMode.AutoHide : SidebarMode.Pinned;
        SwitchSidebarMode(viewModel, next);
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

    private void OnSidebarRevealClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        _sidebarOverlayOpen = !_sidebarOverlayOpen;
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarHoverEdgeEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.SidebarMode == SidebarMode.AutoHide)
        {
            _sidebarOverlayOpen = true;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void OnSidebarBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _sidebarOverlayOpen = false;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void UpdateResponsiveSidebar()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var mode = ResolveSidebarMode(viewModel.SidebarMode);
        if (_currentSidebarMode != mode)
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private SidebarMode ResolveSidebarMode(SidebarMode mode)
    {
        if (mode != SidebarMode.Pinned)
        {
            return mode;
        }

        var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
        var required = LayoutLimits.SidebarMinWidth + LayoutLimits.SplitterSize + GetMainContentMinWidth();
        return width > 0 && (width <= AutoCollapseSidebarWidth || width < required)
            ? SidebarMode.Collapsed
            : mode;
    }

    private void ApplySidebarMode(SidebarMode mode)
    {
        mode = ResolveSidebarMode(mode);
        _currentSidebarMode = mode;
        var mainMinWidth = GetMainContentMinWidth();
        // Keep three columns in every mode: removing columns leaves grid children with
        // out-of-range column indexes or spans and crashes layout.
        var columns = WorkspaceGrid.ColumnDefinitions;
        columns[1].MinWidth = 0;
        columns[1].Width = GridLength.Auto;
        columns[2].MinWidth = mainMinWidth;
        columns[2].Width = new GridLength(1, GridUnitType.Star);

        if (mode == SidebarMode.Pinned)
        {
            _sidebarOverlayOpen = false;
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? Settings.SidebarSettings.DefaultWidth);
            columns[0].MinWidth = LayoutLimits.SidebarMinWidth;
            columns[0].Width = new GridLength(sidebarWidth);
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = double.NaN;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
            SidebarBorder.ZIndex = 0;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, 1);
            SidebarSplitter.IsVisible = true;
            Grid.SetColumn(SidebarSplitter, 1);
            Grid.SetColumn(MainContentGrid, 2);
            SidebarRevealButton.IsVisible = false;
            SidebarHoverEdge.IsVisible = false;
            SidebarOverlayBackdrop.IsVisible = false;
            EnforceLayoutConstraints();
            return;
        }

        if (mode == SidebarMode.Collapsed)
        {
            columns[0].MinWidth = 48;
            columns[0].Width = new GridLength(48);
        }
        else
        {
            columns[0].MinWidth = 0;
            columns[0].Width = new GridLength(0);
        }

        Grid.SetColumn(MainContentGrid, 2);
        SidebarSplitter.IsVisible = false;
        SidebarRevealButton.IsVisible = mode == SidebarMode.Collapsed;
        Grid.SetColumn(SidebarRevealButton, 0);
        SidebarHoverEdge.IsVisible = mode == SidebarMode.AutoHide;

        if (_sidebarOverlayOpen)
        {
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? Settings.SidebarSettings.DefaultWidth);
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = sidebarWidth;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarBorder.ZIndex = 5;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, 3);
            SidebarOverlayBackdrop.IsVisible = true;
        }
        else
        {
            SidebarBorder.IsVisible = false;
            SidebarBorder.ZIndex = 0;
            SidebarOverlayBackdrop.IsVisible = false;
        }

        EnforceLayoutConstraints();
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
            && FindVisualAncestor<ListBox>(control) is { } list)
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
            || FindVisualAncestor<ListBox>(control) is not { } list)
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
            || FindVisualAncestor<ListBoxItem>(control) is not { } row
            || FindVisualAncestor<ListBox>(row) is not { } list)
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
            SetDisabledHint(item, blockedReason);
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
        if (IsWithin(sender as Control, RemoteBranchesList))
        {
            OnRemoteBranchContextRequested(sender, e);
        }
        else if (IsWithin(sender as Control, TagsList))
        {
            OnTagContextRequested(sender, e);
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
        await RunUiAsync(async () =>
        {
            if (string.IsNullOrEmpty(item.Sha)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (control is not null && FindVisualAncestor<ListBoxItem>(control) is { } listItem)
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
        var focusWasInList = IsFocusInside(list);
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
        if (focusWasInList && (hidesSelection || !IsFocusInside(list)))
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

    private (ListBox List, string Key, double Y)? FirstVisibleSidebarRow()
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

    private void OnActiveTabSidebarRowsChanging()
    {
        _sidebarAnchor = SidebarScrollViewer.Offset.Y > 0 ? FirstVisibleSidebarRow() : null;
        _sidebarRowKeys.Clear();
        _sidebarRowsOffset = SidebarScrollViewer.Offset;
        var focused = FindSidebarRow(GetFocusedControl()) as ListBoxItem;
        foreach (var list in SidebarRefLists)
        {
            var selected = (list.SelectedItem as ITreeRow)?.Key;
            var withFocus = focused is not null && IsWithin(focused, list) ? (focused.DataContext as ITreeRow)?.Key : null;
            _sidebarRowKeys.Add((list, selected, withFocus));
        }
    }

    private void OnActiveTabSidebarRowsChanged()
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

            var focused = GetFocusedControl();
            if (withFocus is null
                || rows.IndexOfKey(withFocus) is not (var index and >= 0)
                || !(focused is null || ReferenceEquals(focused, this) || IsWithin(focused, list)))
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

    private void RestoreSidebarPlace(Vector offset, (ListBox List, string Key, double Y)? firstVisible)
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
    private void SubscribeSidebarFilterPlace(RepoTabViewModel tab)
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

        if (ReferenceEquals(_historySelectionTab, tab))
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
            _tabPlaces.TryGetValue(tab, out var saved)
                ? new SidebarFilterPlace(new Vector(0, saved.SidebarOffset), saved.Sidebar)
                : new SidebarFilterPlace(default, null));
    }

    private void OnTabSidebarFilterApplied(RepoTabViewModel tab, string appliedFilter)
    {
        if (appliedFilter.Length > 0)
        {
            if (ReferenceEquals(_historySelectionTab, tab))
            {
                _sidebarFilterPending.Remove(tab);
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(_historySelectionTab, tab))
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
        if (!ReferenceEquals(_historySelectionTab, tab))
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
            if (!ReferenceEquals(_historySelectionTab, tab))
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
        if (_historySelectionTab is { } tab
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
    private void ApplyPendingSidebarFilterPlace(RepoTabViewModel tab)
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

        if (FindVisualAncestor<ListBoxItem>(button) is { } listItem)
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
        await RunUiAsync(async () =>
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
        await RunUiAsync(async () =>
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

        await RunProgressCommandAsync(tab, ProgressTitle.For("Checkout"), (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token));
    }
}
