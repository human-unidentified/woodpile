using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _syncingCommitSelection;

    private void OnCommitFilesSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingCommitSelection
            || sender is not ListBox { ItemsSource: TreeRowsSource<ITreeRow> rows } list
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            // A tab switch changes the items of the list before the window moves to the new tab.
            || !ReferenceEquals(tab, _historySelectionTab))
        {
            return;
        }

        var selected = list.Selection.SelectedIndexes.Select(rows.RowAt).ToList();
        tab.SetSelectedCommitRows(selected, list.SelectedItem as ITreeRow);
    }

    private void OnCommitSelectionChanged() => ApplyCommitSelection();

    private void ApplyCommitSelection()
    {
        if (_historySelectionTab is not { CommitFileRows: { } rows } tab
            || !ReferenceEquals(CommitFilesList.ItemsSource, rows))
        {
            return;
        }

        var wanted = tab.SelectedCommitRows.ToHashSet();
        var selection = CommitFilesList.Selection;
        if (selection.SelectedIndexes.Select(rows.RowAt).ToHashSet().SetEquals(wanted))
        {
            return;
        }

        _syncingCommitSelection = true;
        try
        {
            selection.BeginBatchUpdate();
            selection.Clear();
            for (var i = 0; i < rows.Count && wanted.Count > 0; i++)
            {
                if (wanted.Contains(rows.RowAt(i)))
                {
                    selection.Select(i);
                }
            }

            selection.EndBatchUpdate();
        }
        finally
        {
            _syncingCommitSelection = false;
        }
    }

    private void ToggleCommitFolder(RepoTabViewModel tab, FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        var focused = GetFocusedControl();
        var hadFocus = focused is not null && IsWithin(focused, CommitFilesList);
        var offset = CommitFilesList.Scroll?.Offset;
        tab.SetCommitFolderExpanded(folder, expanded, withSubfolders);
        CommitFilesList.UpdateLayout();
        if (CommitFilesList.Scroll is { } scroll && offset is { } before)
        {
            scroll.Offset = before;
        }

        // The row with the focus can be one of the rows that the folder hid.
        if (hadFocus && (GetFocusedControl() is not { } current || !IsWithin(current, CommitFilesList)))
        {
            FocusCommitRow(folder);
        }
    }

    private void FocusCommitRow(ITreeRow row)
    {
        CommitFilesList.ScrollIntoView(row);
        CommitFilesList.UpdateLayout();
        CommitFilesList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private void OnCommitFolderChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FileFolderRow folder }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            e.Handled = true;
            ToggleCommitFolder(tab, folder, !folder.IsExpanded);
        }
    }

    /// <summary>Left, Right and Enter on a row of the tree. They act on the row with the focus.</summary>
    private bool HandleCommitTreeKey(RepoTabViewModel tab, object? source, Key key)
    {
        if (tab.IsCommitFilesStale
            || (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not ITreeRow row)
        {
            return false;
        }

        var folder = row as FileFolderRow;
        if (key == Key.Enter)
        {
            if (folder is null)
            {
                return false;
            }

            ToggleCommitFolder(tab, folder, !folder.IsExpanded);
            return true;
        }

        if (key == Key.Right && folder is not null)
        {
            if (!folder.IsExpanded)
            {
                ToggleCommitFolder(tab, folder, true);
            }
            else if (tab.CommitFileRows is { } rows && rows.IndexOf(folder) is var index && index + 1 < rows.Count)
            {
                SelectCommitRow(tab, rows.RowAt(index + 1));
            }

            return true;
        }

        if (key != Key.Left)
        {
            return false;
        }

        if (folder is { IsExpanded: true })
        {
            ToggleCommitFolder(tab, folder, false);
            return true;
        }

        if (tab.CommitRowParent(row) is not { } parent)
        {
            return false;
        }

        SelectCommitRow(tab, parent);
        return true;
    }

    private void SelectCommitRow(RepoTabViewModel tab, ITreeRow row)
    {
        tab.SelectCommitRows([row]);
        FocusCommitRow(row);
    }

    private void ShowCommitFolderItems(MenuFlyout flyout, RepoTabViewModel tab, FileFolderRow folder)
    {
        var (allExpanded, allCollapsed) = tab.CommitFolderExpansion(folder);
        var copy = new MenuItem { Header = "Copy folder path" };
        copy.Click += async (_, _) => await RunUiAsync(() => CopyTextAsync(folder.FolderKey), "Copy folder path");
        flyout.Items.Add(copy);

        void Add(string header, bool expand, string? blockedReason)
        {
            var item = new MenuItem { Header = header, IsEnabled = blockedReason is null };
            SetDisabledHint(item, blockedReason);
            item.Click += (_, _) => ToggleCommitFolder(tab, folder, expand, withSubfolders: true);
            flyout.Items.Add(item);
        }

        Add("Expand all", true, DisabledActionRules.ExpandAllBlockedReason(allExpanded));
        Add("Collapse all", false, DisabledActionRules.CollapseAllBlockedReason(allCollapsed));
    }
}
