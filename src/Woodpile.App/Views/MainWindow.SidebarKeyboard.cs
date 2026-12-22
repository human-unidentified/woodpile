using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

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
                else if (menuRow.DataContext is StashEntry menuStash && menuRow is Button stashButton)
                {
                    e.Handled = true;
                    ShowStashContextMenu(stashButton, menuStash, tab, showAtPointer: false);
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
                    && !branch.IsGroup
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
                        await DeleteBranchWithConfirmationAsync(tab, branch);
                    }

                    return;
                }

                if (e.Key == Key.Delete
                    && row?.DataContext is SidebarRefItem refItem
                    && !refItem.IsGroup
                    && !string.IsNullOrEmpty(refItem.Name))
                {
                    if (IsWithin(row, RemoteBranchesList))
                    {
                        e.Handled = true;
                        await DeleteRemoteBranchWithConfirmationAsync(tab, refItem.Name);
                    }
                    else if (IsWithin(row, TagsList))
                    {
                        e.Handled = true;
                        await DeleteTagWithDialogAsync(viewModel, tab, refItem.Name);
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
                if (spaceRow is ListBoxItem spaceItem && FindOwningRefList(spaceItem) is { } spaceList && IsSidebarGroupItem(spaceItem.DataContext))
                {
                    e.Handled = true;
                    ToggleSidebarGroup(tab, spaceList, spaceItem.DataContext);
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
                if (current is null || !current.IsEffectivelyEnabled)
                {
                    return;
                }

                e.Handled = true;
                CancelPendingBranchClick();
                if (current is ListBoxItem { DataContext: BranchItem enterBranch } && enterBranch.IsGroup)
                {
                    ToggleSidebarGroup(tab, LocalBranchesList, enterBranch);
                    return;
                }

                if (current is ListBoxItem { DataContext: SidebarRefItem enterRef } enterItem && enterRef.IsGroup)
                {
                    if (FindOwningRefList(enterItem) is { } groupList)
                    {
                        ToggleSidebarGroup(tab, groupList, enterRef);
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
                        await CheckoutRemoteBranchWithDialogAsync(tab, enterRefLeaf.Name);
                    }
                    else if (IsWithin(current, TagsList) && !string.IsNullOrEmpty(enterRefLeaf.Sha))
                    {
                        await CheckoutTagDetachedAsync(tab, enterRefLeaf.Name, enterRefLeaf.Sha);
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
                    DispatcherTimer.RunOnce(FocusChangesList, TimeSpan.FromMilliseconds(100));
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
                    && !targetBranch.IsGroup
                    && !string.IsNullOrWhiteSpace(targetBranch.Name))
                {
                    await FocusBranchFromListAsync(tab, targetBranch);
                }

                return;
            }

            var rows = GetOrderedSidebarFocusRows();
            if (rows.Count == 0)
            {
                e.Handled = true;
                return;
            }

            var entry = current is ListBoxItem item ? FindOwningRefList(item) : current;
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
                var edge = delta > 0 ? -1 : targetList.ItemCount;
                if (FindAdjacentRefListItem(targetList, edge, delta) is { } edgeItem)
                {
                    SelectAndFocusListRow(edgeItem, NavigationMethod.Directional);
                    if (edgeItem.DataContext is BranchItem targetBranch
                        && !targetBranch.IsGroup
                        && !string.IsNullOrWhiteSpace(targetBranch.Name))
                    {
                        await FocusBranchFromListAsync(tab, targetBranch);
                    }
                }

                return;
            }

            target.Focus(NavigationMethod.Directional);
            target.BringIntoView();
        }, "Sidebar action");
    }

    private bool IsSidebarFocusRow(Control control) =>
        control.IsEffectivelyVisible
        && control.IsEffectivelyEnabled
        && ((control is Button && control.Focusable && !IsInRefList(control))
            || (control is ListBox { ItemCount: > 0 } && IsInRefList(control)));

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

    private static ListBoxItem? FindAdjacentRefListItem(ListBox list, ListBoxItem current, int delta)
    {
        var index = list.IndexFromContainer(current);
        if (index < 0 && current.DataContext is not null)
        {
            index = list.Items.IndexOf(current.DataContext);
        }

        return FindAdjacentRefListItem(list, index, delta);
    }

    private static ListBoxItem? FindAdjacentRefListItem(ListBox list, int index, int delta)
    {
        for (var i = index + delta; i >= 0 && i < list.ItemCount; i += delta)
        {
            var item = list.Items[i];
            var isFocusableItem = item is BranchItem { IsGroup: false }
                || item is SidebarRefItem { IsGroup: false };
            if (!isFocusableItem || item is null)
            {
                continue;
            }

            list.SelectedItem = item;
            list.ScrollIntoView(item);
            if (list.ContainerFromItem(item) is null)
            {
                list.UpdateLayout();
            }

            if (list.ContainerFromItem(item) is ListBoxItem container)
            {
                return container;
            }
        }

        return null;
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

    private Control? GetFocusedControl() =>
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

    private static void SelectAndFocusListRow(ListBoxItem item, NavigationMethod method)
    {
        for (Visual? parent = item.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
        {
            if (parent is ListBox list)
            {
                list.SelectedItem = item.DataContext;
                break;
            }
        }

        item.Focus(method);
        item.BringIntoView();
    }

    private void RestoreLocalBranchSelection(string branchName)
    {
        BranchItem? item = null;
        foreach (var candidate in LocalBranchesList.Items)
        {
            if (candidate is BranchItem branch
                && !branch.IsGroup
                && string.Equals(branch.Name, branchName, StringComparison.Ordinal))
            {
                item = branch;
                break;
            }
        }

        if (item is null)
        {
            return;
        }

        LocalBranchesList.SelectedItem = item;
        if (LocalBranchesList.ContainerFromItem(item) is { } container)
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
        if (focused is null || IsWithin(focused, LocalBranchesList))
        {
            RestoreLocalBranchSelection(branch.Name);
        }
    }

    private static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    private static bool IsWithin(Control? control, Control ancestor)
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
            if (visual is ListBoxItem { DataContext: BranchItem or SidebarRefItem } listBoxItem)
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
