using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnSidebarKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var focused = GetFocusedControl();
            if (FindVisualAncestor<TextBox>(focused) is not null)
            {
                return;
            }

            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || !viewModel.CanRunCommands)
            {
                return;
            }

            if (IsContextMenuKey(e))
            {
                var menuRow = FindSidebarRow(focused);
                if (menuRow is null)
                {
                    return;
                }

                CancelPendingBranchClick();
                if (menuRow.DataContext is BranchItem menuBranch && !string.IsNullOrEmpty(menuBranch.Name))
                {
                    e.Handled = true;
                    await ShowBranchContextMenuAsync(
                        menuRow,
                        menuBranch,
                        viewModel,
                        tab,
                        showAtPointer: false);
                }
                else if (menuRow.DataContext is SidebarRefItem refItem && !string.IsNullOrEmpty(refItem.Name))
                {
                    if (IsWithin(menuRow, RemoteBranchesList))
                    {
                        e.Handled = true;
                        await ShowRemoteBranchContextMenuAsync(
                            menuRow,
                            refItem,
                            tab,
                            showAtPointer: false);
                    }
                    else if (IsWithin(menuRow, TagsList))
                    {
                        e.Handled = true;
                        await ShowTagContextMenuAsync(
                            menuRow,
                            refItem,
                            viewModel,
                            tab,
                            showAtPointer: false);
                    }
                }
                else if (menuRow is ListBoxItem { DataContext: SidebarFolderRow menuFolder } menuItem
                    && FindOwningRefList(menuItem) is { } menuList)
                {
                    e.Handled = true;
                    ShowSidebarFolderMenu(menuRow, tab, menuList, menuFolder, showAtPointer: false);
                }
                else if (menuRow.DataContext is StashItem menuStash && menuRow is Button stashButton)
                {
                    e.Handled = true;
                    ShowStashContextMenu(stashButton, menuStash, viewModel, tab, showAtPointer: false);
                }

                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            if (e.Key is Key.F2 or Key.Delete)
            {
                CancelPendingBranchClick();
                var row = FindSidebarRow(focused);
                if (row?.DataContext is BranchItem branch
                    && !string.IsNullOrEmpty(branch.Name))
                {
                    if (e.Key == Key.F2)
                    {
                        e.Handled = true;
                        await RenameBranchWithPromptAsync(tab, branch);
                    }
                    else if (branch.IsCurrent)
                    {
                        e.Handled = true;
                        viewModel.StatusMessage = DisabledActionRules.DeleteBranchBlockedReason(true)!;
                    }
                    else
                    {
                        e.Handled = true;
                        await viewModel.Branches.DeleteAsync(tab, branch);
                    }

                    return;
                }

                if (e.Key == Key.Delete
                    && row?.DataContext is SidebarRefItem refItem
                    && !string.IsNullOrEmpty(refItem.Name))
                {
                    if (IsWithin(row, RemoteBranchesList))
                    {
                        e.Handled = true;
                        await viewModel.Branches.DeleteRemoteAsync(tab, refItem);
                    }
                    else if (IsWithin(row, TagsList))
                    {
                        e.Handled = true;
                        await viewModel.Tags.DeleteAsync(tab, refItem.Name);
                    }
                }

                return;
            }

            if (e.Key is Key.Left or Key.Right)
            {
                var navigationRow = FindSidebarRow(focused);
                if (navigationRow is ListBoxItem navigationItem && FindOwningRefList(navigationItem) is { } list)
                {
                    e.Handled = true;
                    HandleSidebarExpandKey(tab, list, navigationItem, e.Key);
                }

                return;
            }

            if (e.Key == Key.Space)
            {
                var spaceRow = FindSidebarRow(focused);
                if (spaceRow is ListBoxItem { DataContext: SidebarFolderRow spaceFolder } spaceItem
                    && FindOwningRefList(spaceItem) is { } spaceList)
                {
                    e.Handled = true;
                    ToggleSidebarFolder(tab, spaceList, spaceFolder);
                }

                return;
            }

            if (e.Key is not (Key.Up or Key.Down or Key.Enter))
            {
                return;
            }

            var current = FindSidebarRow(focused);
            if (e.Key == Key.Enter)
            {
                // A toggle button changes its state only when it handles the key itself.
                if (current is null or ToggleButton || !current.IsEffectivelyEnabled)
                {
                    return;
                }

                e.Handled = true;
                CancelPendingBranchClick();
                if (current is ListBoxItem { DataContext: SidebarFolderRow enterFolder } folderItem)
                {
                    if (FindOwningRefList(folderItem) is { } folderList)
                    {
                        ToggleSidebarFolder(tab, folderList, enterFolder);
                    }

                    return;
                }

                if (current is ListBoxItem { DataContext: BranchItem enterBranchLeaf }
                    && !string.IsNullOrWhiteSpace(enterBranchLeaf.Name))
                {
                    await ActivateBranchAsync(viewModel, tab, enterBranchLeaf);
                    return;
                }

                if (current is ListBoxItem { DataContext: SidebarRefItem enterRefLeaf }
                    && !string.IsNullOrEmpty(enterRefLeaf.Name))
                {
                    if (IsWithin(current, RemoteBranchesList))
                    {
                        await viewModel.Branches.CheckoutRemoteAsync(tab, enterRefLeaf.Name);
                    }
                    else if (IsWithin(current, TagsList) && !string.IsNullOrEmpty(enterRefLeaf.Sha))
                    {
                        await viewModel.Tags.CheckoutDetachedAsync(tab, enterRefLeaf.Name, enterRefLeaf.Sha);
                    }

                    return;
                }

                if (current is not Button currentButton)
                {
                    return;
                }

                if (currentButton.DataContext is SubmoduleItem submodule)
                {
                    App.FireAndForget(OpenSubmoduleAsync(viewModel, tab, submodule), "Open submodule");
                    return;
                }

                var wasChangesView = tab.IsChangesView;
                currentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, currentButton));
                if (!wasChangesView && tab.IsChangesView)
                {
                    UiTimer.RunOnce(ChangesOverlay.FocusChangesList, TimeSpan.FromMilliseconds(100));
                }

                return;
            }

            CancelPendingBranchClick();
            var delta = e.Key == Key.Down ? 1 : -1;
            if (current is ListBoxItem currentListItem
                && FindOwningRefList(currentListItem) is { } ownerList
                && FindAdjacentRefListItem(ownerList, currentListItem, delta) is { } adjacentItem)
            {
                e.Handled = true;
                SelectAndFocusListRow(adjacentItem, NavigationMethod.Directional);
                if (adjacentItem.DataContext is BranchItem targetBranch
                    && !string.IsNullOrWhiteSpace(targetBranch.Name))
                {
                    await FocusBranchFromListAsync(tab, targetBranch);
                }

                return;
            }

            var rowList = current is Button ? FindOwningRowList(current) : null;
            if (rowList is not null)
            {
                var adjacent = rowList.IndexOfRow(current!) + delta;
                if (adjacent >= 0 && adjacent < rowList.ItemCount)
                {
                    e.Handled = true;
                    rowList.FocusRow(adjacent);
                    return;
                }
            }

            var rows = GetOrderedSidebarFocusRows();
            if (rows.Count == 0)
            {
                e.Handled = true;
                return;
            }

            var entry = current is ListBoxItem item ? FindOwningRefList(item) : (Control?)rowList ?? current;
            var index = entry is null ? -1 : rows.IndexOf(entry);
            var next = e.Key == Key.Down
                ? (index < 0 ? 0 : Math.Min(index + 1, rows.Count - 1))
                : (index < 0 ? rows.Count - 1 : Math.Max(index - 1, 0));
            e.Handled = true;
            if (next == index)
            {
                return;
            }

            var target = rows[next];
            if (target is ListBox targetList)
            {
                if (FocusRefListRow(targetList, delta > 0 ? 0 : targetList.ItemCount - 1) is { } edgeItem)
                {
                    if (edgeItem.DataContext is BranchItem targetBranch
                        && !string.IsNullOrWhiteSpace(targetBranch.Name))
                    {
                        await FocusBranchFromListAsync(tab, targetBranch);
                    }
                }

                return;
            }

            if (target is VirtualRowsControl targetRows)
            {
                targetRows.FocusRow(delta > 0 ? 0 : targetRows.ItemCount - 1);
                return;
            }

            target.Focus(NavigationMethod.Directional);
            target.BringIntoView();
        }, "Sidebar action");
    }

    private bool IsSidebarFocusRow(Control control) =>
        control.IsEffectivelyVisible
        && control.IsEffectivelyEnabled
        && ((control is Button && control.Focusable && !IsInRefList(control) && FindOwningRowList(control) is null)
            || (control is ListBox { ItemCount: > 0 } && IsInRefList(control))
            || control is VirtualRowsControl { ItemCount: > 0 });

    private static VirtualRowsControl? FindOwningRowList(Control row) => FindVisualAncestor<VirtualRowsControl>(row);

    private bool IsInRefList(Control control) =>
        IsWithin(control, LocalBranchesList)
        || IsWithin(control, RemoteBranchesList)
        || IsWithin(control, TagsList);

    private ListBox? FindOwningRefList(ListBoxItem item)
    {
        for (Visual? parent = item.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
        {
            if (parent is ListBox list
                && (ReferenceEquals(list, LocalBranchesList)
                    || ReferenceEquals(list, RemoteBranchesList)
                    || ReferenceEquals(list, TagsList)))
            {
                return list;
            }
        }

        return null;
    }

    private ListBoxItem? FindAdjacentRefListItem(ListBox list, ListBoxItem current, int delta)
    {
        var index = list.IndexFromContainer(current);
        if (index < 0 && current.DataContext is not null)
        {
            index = list.Items.IndexOf(current.DataContext);
        }

        var next = index + delta;
        return index >= 0 && next >= 0 && next < list.ItemCount ? FocusRefListRow(list, next) : null;
    }

    // Each ref list is one entry: it keeps rows far outside the view, so their positions give no order.
    // The fixed part and the scrolled part are ordered separately, because scrolled rows move above the fixed ones.
    private List<Control> GetOrderedSidebarFocusRows() =>
        [.. GetOrderedRows(SidebarPinnedGrid), .. GetOrderedRows(SidebarContentGrid)];

    private IEnumerable<Control> GetOrderedRows(Control root) =>
        root.GetVisualDescendants()
            .OfType<Control>()
            .Where(IsSidebarFocusRow)
            .Select(control => (Control: control, Position: control.TranslatePoint(default, root)))
            .Where(entry => entry.Position is not null)
            .OrderBy(entry => entry.Position!.Value.Y)
            .ThenBy(entry => entry.Position!.Value.X)
            .Select(entry => entry.Control);

    internal Control? GetFocusedControl() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    private bool IsFocusInside(Control control) =>
        GetFocusedControl() is { } focused && IsWithin(focused, control);

    private static T? FindVisualAncestor<T>(Control? control) where T : Control
    {
        for (Visual? visual = control; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T match)
            {
                return match;
            }
        }

        return null;
    }

    private void SelectAndFocusListRow(ListBoxItem item, NavigationMethod method)
    {
        for (Visual? parent = item.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
        {
            if (parent is ListBox list)
            {
                list.SelectedItem = item.DataContext;
                // Also when the row was already selected: clicking it in a filter still counts.
                RecordSelectedDuringFilter(list, (item.DataContext as ITreeRow)?.Key);
                break;
            }
        }

        item.Focus(method);
        item.BringIntoView();
    }

    private void RestoreLocalBranchSelection(string branchName)
    {
        var index = (LocalBranchesList.ItemsSource as TreeRowsSource<ITreeRow>)?.IndexOfKey("leaf:" + branchName) ?? -1;
        if (index < 0)
        {
            return;
        }

        var item = LocalBranchesList.Items[index];
        // Restoring the clicked branch after its commit is focused is not a new selection in a filter.
        _restoringSidebarSelection = true;
        try
        {
            LocalBranchesList.SelectedItem = item;
        }
        finally
        {
            _restoringSidebarSelection = false;
        }

        LocalBranchesList.UpdateLayout();
        if (LocalBranchesList.ContainerFromIndex(index) is null)
        {
            LocalBranchesList.ScrollIntoView(index);
            LocalBranchesList.UpdateLayout();
        }

        if (LocalBranchesList.ContainerFromIndex(index) is { } container)
        {
            container.Focus(NavigationMethod.Directional);
            container.BringIntoView();
        }
    }

    private async Task FocusBranchFromListAsync(RepoTabViewModel tab, BranchItem branch)
    {
        var focusWasInList = IsFocusInside(LocalBranchesList);
        await tab.FocusBranchAsync(branch.Name);
        if (!focusWasInList)
        {
            return;
        }

        var focused = GetFocusedControl();
        if (focused is null
            || (IsWithin(focused, LocalBranchesList)
                && (FindSidebarRow(focused)?.DataContext as ITreeRow)?.Key == "leaf:" + branch.Name))
        {
            RestoreLocalBranchSelection(branch.Name);
        }
    }

    private static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    internal static bool IsWithin(Control? control, Control ancestor)
    {
        Visual? current = control;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private static Control? FindSidebarRow(Control? focused)
    {
        if (focused is null)
        {
            return null;
        }

        for (Visual? visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem { DataContext: ITreeRow } listBoxItem)
            {
                return listBoxItem;
            }

            if (visual is Button parentButton)
            {
                return parentButton;
            }
        }

        if (focused is ListBoxItem or ListBox)
        {
            return focused.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(button => button.IsEffectivelyVisible);
        }

        return null;
    }
}
