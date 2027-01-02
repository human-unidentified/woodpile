using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    /// <summary>One list with a file tree: the commit files or a list of Changes.</summary>
    internal sealed record TreeList(
        ListBox List,
        TreeRowsSource<ITreeRow> Rows,
        Action<FileFolderRow, bool, bool> SetExpanded,
        Func<FileFolderRow, (bool AllExpanded, bool AllCollapsed)> Expansion,
        Action<ITreeRow> SelectOnly);

    private TreeList? TreeOf(RepoTabViewModel tab, FileFolderRow folder) =>
        folder.IsStaged is { } isStaged ? ChangesOverlay.ChangeTree(tab, isStaged) : CommitTree(tab);

    internal TreeList? CommitTree(RepoTabViewModel tab) =>
        tab.CommitDetails.IsCommitFilesStale || tab.CommitDetails.CommitFileRows is not { } rows
            ? null
            : new TreeList(
                DetailsBorder.CommitFilesList,
                rows,
                tab.CommitDetails.SetCommitFolderExpanded,
                tab.CommitDetails.CommitFolderExpansion,
                row => tab.CommitDetails.SelectCommitRows([row]));

    internal static bool IsRowInView(ListBox list, int index, double viewHeight) =>
        list.ContainerFromIndex(index) is { } container
        && container.TranslatePoint(default, list) is { } top
        && top.Y >= -0.5
        && top.Y + container.Bounds.Height <= viewHeight + 0.5;

    // After an expand: a selected file of the folder that is on screen. Else the folder.
    private ITreeRow FolderFocusTarget(TreeList tree, FileFolderRow folder, bool expanded)
    {
        if (!expanded)
        {
            return folder;
        }

        foreach (var index in tree.List.Selection.SelectedIndexes.Order())
        {
            if (tree.Rows.RowAt(index) is FileFolderRow || !IsRowInView(tree.List, index, tree.List.Bounds.Height))
            {
                continue;
            }

            var file = tree.Rows.RowAt(index);
            for (var parent = tree.Rows.ParentOf(file); parent is not null; parent = tree.Rows.ParentOf(parent))
            {
                if (ReferenceEquals(parent, folder))
                {
                    return file;
                }
            }
        }

        return folder;
    }

    private void ToggleFolder(TreeList tree, FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        var focused = GetFocusedControl();
        var hadFocus = focused is not null && IsWithin(focused, tree.List);
        var offset = tree.List.Scroll?.Offset;
        tree.SetExpanded(folder, expanded, withSubfolders);
        tree.List.UpdateLayout();
        if (tree.List.Scroll is { } scroll && offset is { } before)
        {
            scroll.Offset = before;
        }

        // The row with the focus can be one of the rows that the folder hid.
        if (hadFocus && (GetFocusedControl() is not { } current || !IsWithin(current, tree.List)))
        {
            FocusRow(tree.List, FolderFocusTarget(tree, folder, expanded));
        }
    }

    private static void FocusRow(ListBox list, ITreeRow row)
    {
        list.ScrollIntoView(row);
        list.UpdateLayout();
        list.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private void OnFolderChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FileFolderRow folder }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab }
            && TreeOf(tab, folder) is { } tree)
        {
            e.Handled = true;
            ToggleFolder(tree, folder, !folder.IsExpanded);
        }
    }

    /// <summary>Left, Right and Enter on a row of the tree. They act on the row with the focus.</summary>
    internal bool HandleTreeKey(TreeList tree, object? source, Key key)
    {
        if ((source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not ITreeRow row)
        {
            return false;
        }

        var (action, target) = TreeKeys.ActionFor(tree.Rows, row, key);
        if (action == TreeKeyAction.Select)
        {
            tree.SelectOnly(target);
            FocusRow(tree.List, target);
        }
        else if (action != TreeKeyAction.None)
        {
            ToggleFolder(tree, (FileFolderRow)target, action == TreeKeyAction.Expand);
        }

        return action != TreeKeyAction.None;
    }

    private void AddFolderItems(MenuFlyout flyout, TreeList tree, FileFolderRow folder)
    {
        var (allExpanded, allCollapsed) = tree.Expansion(folder);
        var copy = new MenuItem { Header = "Copy folder path" };
        copy.Click += async (_, _) => await RunUiAsync(() => CopyTextAsync(folder.FolderKey), "Copy folder path");
        flyout.Items.Add(copy);

        void Add(string header, bool expand, string? blockedReason)
        {
            var item = new MenuItem { Header = header, IsEnabled = blockedReason is null };
            SetDisabledHint(item, blockedReason);
            item.Click += (_, _) =>
            {
                ToggleFolder(tree, folder, expand, withSubfolders: true);
                // Posted: the menu gives the focus back first.
                Dispatcher.UIThread.Post(() => FocusRow(tree.List, FolderFocusTarget(tree, folder, expand)));
            };
            flyout.Items.Add(item);
        }

        Add("Expand all", true, DisabledActionRules.ExpandAllBlockedReason(allExpanded));
        Add("Collapse all", false, DisabledActionRules.CollapseAllBlockedReason(allCollapsed));
    }
}
