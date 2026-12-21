using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Woodpile.App.ViewModels;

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

        var maxOffset = Math.Max(0, SidebarScrollViewer.Extent.Height - SidebarScrollViewer.Viewport.Height);
        var offset = Math.Min(_pendingSidebarScrollOffset, maxOffset);
        _restoreSidebarScroll = false;
        SidebarScrollViewer.Offset = new Vector(0, offset);
    }

    private void OnMenuSidebarClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string mode } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchSidebarMode(viewModel, mode);
        }
    }

    private void SwitchSidebarMode(MainWindowViewModel viewModel, string mode)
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

        var next = viewModel.SidebarMode == "Pinned" ? "AutoHide" : "Pinned";
        SwitchSidebarMode(viewModel, next);
    }

    private void OnSidebarSectionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not Button { Tag: string section })
        {
            return;
        }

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

        UpdateSidebarLayout();
    }

    private void UpdateSidebarLayout()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var sidebarHeight = SidebarScrollViewer.Bounds.Height;
        if (sidebarHeight > 0)
        {
            var maxHeight = sidebarHeight * SidebarWorktreesMaxHeightRatio;
            if (Math.Abs(SidebarWorktreesScroll.MaxHeight - maxHeight) > 0.01)
            {
                SidebarWorktreesScroll.MaxHeight = maxHeight;
            }
        }

        var hasRefList = viewModel.SidebarRemotesExpanded || viewModel.SidebarTagsExpanded;
        var hasExpandedList = viewModel.SidebarBranchesExpanded || hasRefList;
        if (!hasExpandedList)
        {
            if (SidebarScrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Auto)
            {
                SidebarScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }

            SetSidebarListRowExpanded(LocalBranchesList, false, 0);
            SetSidebarListRowExpanded(RemoteBranchesList, false, 0);
            SetSidebarListRowExpanded(TagsList, false, 0);
            return;
        }

        // Each expanded list row is Auto with MaxHeight: short lists keep their content height and only
        // the lists that need more room share the remaining sidebar height.
        var listStates = new (Control List, bool Expanded, int RowCount, double Weight)[]
        {
            (LocalBranchesList, viewModel.SidebarBranchesExpanded, LocalBranchesList.ItemCount, hasRefList ? 0.25 : 1),
            (RemoteBranchesList, viewModel.SidebarRemotesExpanded, RemoteBranchesList.ItemCount, 1),
            (TagsList, viewModel.SidebarTagsExpanded, TagsList.ItemCount, 1),
        };
        var listRowIndices = new int[listStates.Length];
        for (var index = 0; index < listStates.Length; index++)
        {
            listRowIndices[index] = Grid.GetRow(listStates[index].List);
        }

        if (sidebarHeight <= 0)
        {
            // Not measured yet: show up to eight rows per expanded list until the first layout pass gives a height.
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                SetSidebarListRowExpanded(
                    state.List,
                    state.Expanded,
                    state.Expanded ? Math.Min(state.RowCount, SidebarListFullRows) * SidebarListRowHeight : 0);
            }

            if (SidebarScrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
            {
                SidebarScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }

            return;
        }

        var available = Math.Max(0, sidebarHeight - GetSidebarNonListHeight(listRowIndices));
        var shortHeight = 0.0;
        var minLongHeight = 0.0;
        for (var index = 0; index < listStates.Length; index++)
        {
            var state = listStates[index];
            if (!state.Expanded)
            {
                continue;
            }

            var natural = state.RowCount * SidebarListRowHeight;
            if (state.RowCount <= SidebarListFullRows)
            {
                shortHeight += natural;
            }
            else
            {
                minLongHeight += Math.Min(state.RowCount, SidebarListMinRows) * SidebarListRowHeight;
            }
        }

        var useOuterScroll = shortHeight + minLongHeight > available + 0.01;
        var scrollVisibility = useOuterScroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (SidebarScrollViewer.VerticalScrollBarVisibility != scrollVisibility)
        {
            SidebarScrollViewer.VerticalScrollBarVisibility = scrollVisibility;
        }

        var maxHeights = new double[listStates.Length];
        if (useOuterScroll)
        {
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                if (state.Expanded)
                {
                    maxHeights[index] = Math.Min(state.RowCount, SidebarListFullRows) * SidebarListRowHeight;
                }
            }
        }
        else
        {
            var remaining = available;
            var longLists = new List<int>();
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                if (!state.Expanded)
                {
                    continue;
                }

                if (state.RowCount <= SidebarListFullRows)
                {
                    maxHeights[index] = state.RowCount * SidebarListRowHeight;
                    remaining = Math.Max(0, remaining - maxHeights[index]);
                }
                else
                {
                    longLists.Add(index);
                }
            }

            while (longLists.Count > 0)
            {
                var totalWeight = longLists.Sum(index => listStates[index].Weight);
                var capped = false;
                for (var longIndex = 0; longIndex < longLists.Count; longIndex++)
                {
                    var index = longLists[longIndex];
                    var natural = listStates[index].RowCount * SidebarListRowHeight;
                    var share = totalWeight > 0 ? remaining * listStates[index].Weight / totalWeight : 0;
                    if (natural <= share + 0.01)
                    {
                        maxHeights[index] = natural;
                        remaining = Math.Max(0, remaining - natural);
                        longLists.RemoveAt(longIndex);
                        capped = true;
                        break;
                    }
                }

                if (capped)
                {
                    continue;
                }

                foreach (var index in longLists)
                {
                    maxHeights[index] = totalWeight > 0
                        ? remaining * listStates[index].Weight / totalWeight
                        : 0;
                }

                break;
            }
        }

        for (var index = 0; index < listStates.Length; index++)
        {
            var state = listStates[index];
            SetSidebarListRowExpanded(state.List, state.Expanded, maxHeights[index]);
        }

        if (!useOuterScroll && SidebarScrollViewer.Offset.Y != 0)
        {
            SidebarScrollViewer.Offset = new Vector(0, 0);
        }
    }

    private double GetSidebarNonListHeight(int[] listRows)
    {
        var rows = SidebarContentGrid.RowDefinitions;
        var total = SidebarContentGrid.Margin.Top + SidebarContentGrid.Margin.Bottom;
        total += SidebarContentGrid.RowSpacing * Math.Max(0, rows.Count - 1);
        for (var index = 0; index < rows.Count; index++)
        {
            if (Array.IndexOf(listRows, index) < 0)
            {
                total += rows[index].ActualHeight;
            }
        }

        return total;
    }

    private void SetSidebarListRowExpanded(Control list, bool expanded, double maxHeight)
    {
        var row = Grid.GetRow(list);
        if (row < 0 || row >= SidebarContentGrid.RowDefinitions.Count)
        {
            return;
        }

        var definition = SidebarContentGrid.RowDefinitions[row];
        if (!definition.Height.Equals(GridLength.Auto))
        {
            definition.Height = GridLength.Auto;
        }

        if (definition.MinHeight != 0)
        {
            definition.MinHeight = 0;
        }

        var targetMaxHeight = expanded ? Math.Max(0, maxHeight) : double.PositiveInfinity;
        if (double.IsPositiveInfinity(definition.MaxHeight) && double.IsPositiveInfinity(targetMaxHeight))
        {
            return;
        }

        if (Math.Abs(definition.MaxHeight - targetMaxHeight) > 0.01)
        {
            definition.MaxHeight = targetMaxHeight;
        }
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
        if (DataContext is MainWindowViewModel viewModel && viewModel.SidebarMode == "AutoHide")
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
        if (!string.Equals(_currentSidebarMode, mode, StringComparison.Ordinal))
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private string ResolveSidebarMode(string mode)
    {
        if (mode != "Pinned")
        {
            return mode;
        }

        var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
        var required = LayoutLimits.SidebarMinWidth + LayoutLimits.SplitterSize + GetMainContentMinWidth();
        return width > 0 && (width <= AutoCollapseSidebarWidth || width < required)
            ? "Collapsed"
            : mode;
    }

    private void ApplySidebarMode(string mode)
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

        if (mode == "Pinned")
        {
            _sidebarOverlayOpen = false;
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? 260);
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

        if (mode == "Collapsed")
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
        SidebarRevealButton.IsVisible = mode == "Collapsed";
        Grid.SetColumn(SidebarRevealButton, 0);
        SidebarHoverEdge.IsVisible = mode == "AutoHide";

        if (_sidebarOverlayOpen)
        {
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? 260);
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

    private void OnBranchGroupTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: BranchItem { IsGroup: true } branch }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            e.Handled = true;
            tab.ToggleBranchGroup(branch.FullPath);
        }
    }

    private void OnSidebarRefTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: SidebarRefItem item })
        {
            return;
        }

        if (item.IsGroup)
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } groupTab })
            {
                e.Handled = true;
                if (IsWithin(sender as Control, RemoteBranchesList))
                {
                    groupTab.ToggleRemoteGroup(item.FullPath);
                }
                else if (IsWithin(sender as Control, TagsList))
                {
                    groupTab.ToggleTagGroup(item.FullPath);
                }
            }

            return;
        }

        App.FireAndForget(OpenSidebarRefAsync(sender as Control, item), "Open commit");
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

    private static bool IsSidebarGroupItem(object? dataContext) =>
        dataContext is BranchItem { IsGroup: true } or SidebarRefItem { IsGroup: true };

    private void ToggleSidebarGroup(RepoTabViewModel tab, ListBox list, object? dataContext)
    {
        if (dataContext is BranchItem { IsGroup: true } branch)
        {
            tab.ToggleBranchGroup(branch.FullPath);
        }
        else if (dataContext is SidebarRefItem { IsGroup: true } item)
        {
            if (ReferenceEquals(list, RemoteBranchesList))
            {
                tab.ToggleRemoteGroup(item.FullPath);
            }
            else if (ReferenceEquals(list, TagsList))
            {
                tab.ToggleTagGroup(item.FullPath);
            }
        }
    }

    private void HandleSidebarExpandKey(RepoTabViewModel tab, ListBox list, ListBoxItem row, Key key)
    {
        var data = row.DataContext;
        var isGroup = IsSidebarGroupItem(data);
        var isExpanded = data switch
        {
            BranchItem branch => branch.IsExpanded,
            SidebarRefItem item => item.IsExpanded,
            _ => true,
        };

        if (key == Key.Right)
        {
            if (isGroup && !isExpanded)
            {
                ToggleSidebarGroup(tab, list, data);
            }

            return;
        }

        if (isGroup && isExpanded)
        {
            ToggleSidebarGroup(tab, list, data);
            return;
        }

        FocusParentSidebarGroup(list, row);
    }

    private static void FocusParentSidebarGroup(ListBox list, ListBoxItem row)
    {
        var parentPath = row.DataContext switch
        {
            BranchItem { IsGroup: true } branch => GetParentGroupPath(branch.FullPath),
            BranchItem branch => GetParentGroupPathFromName(branch.Name),
            SidebarRefItem { IsGroup: true } item => GetParentGroupPath(item.FullPath),
            SidebarRefItem item => GetParentGroupPathFromName(item.Name),
            _ => null,
        };
        if (parentPath is null)
        {
            return;
        }

        foreach (var candidate in list.Items)
        {
            var isParent = candidate switch
            {
                BranchItem { IsGroup: true } group => string.Equals(group.FullPath, parentPath, StringComparison.Ordinal),
                SidebarRefItem { IsGroup: true } group => string.Equals(group.FullPath, parentPath, StringComparison.Ordinal),
                _ => false,
            };
            if (isParent && candidate is not null && list.ContainerFromItem(candidate) is ListBoxItem container)
            {
                SelectAndFocusListRow(container, NavigationMethod.Directional);
                container.BringIntoView();
                return;
            }
        }
    }

    private static string? GetParentGroupPath(string fullPath)
    {
        var trimmed = fullPath.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash > 0 ? trimmed[..(slash + 1)] : null;
    }

    private static string? GetParentGroupPathFromName(string name)
    {
        var slash = name.LastIndexOf('/');
        return slash > 0 ? name[..(slash + 1)] : null;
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

    private async void OnBranchClickTimerTick(object? sender, EventArgs e)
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

        await RunProgressCommandAsync(tab, "Checkout", (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token));
    }
}
