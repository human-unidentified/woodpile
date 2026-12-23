using System.ComponentModel;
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

    private void OnCommitRowsClearing()
    {
        if (_historySelectionTab is { } tab && CommitFilesList.Scroll is { } scroll)
        {
            tab.CommitListOffset = scroll.Offset.Y;
        }
    }

    private void ShowCommitRows(double? offset, bool reveal)
    {
        if (_historySelectionTab is not { CommitFileRows: { } rows }
            || !ReferenceEquals(CommitFilesList.ItemsSource, rows))
        {
            return;
        }

        // The list keeps the offset of the rows that it showed before.
        CommitFilesList.UpdateLayout();
        if (offset is { } y && CommitFilesList.Scroll is { } scroll)
        {
            scroll.Offset = new Vector(scroll.Offset.X, y);
            CommitFilesList.UpdateLayout();
        }

        if (reveal && FirstSelectedCommitIndex() is var index and >= 0)
        {
            CommitFilesList.ScrollIntoView(index);
        }
    }

    // The commit header can grow after the list is shown, for example when its buttons appear.
    private void OnCommitFilesSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var before = e.PreviousSize.Height;
        if (e.NewSize.Height >= before && before > 0)
        {
            return;
        }

        var index = FirstSelectedCommitIndex();
        if (index >= 0 && (before == 0 || IsCommitRowInView(index, before)))
        {
            Dispatcher.UIThread.Post(() => CommitFilesList.ScrollIntoView(index));
        }
    }

    private int FirstSelectedCommitIndex() =>
        CommitFilesList.Selection.SelectedIndexes is { Count: > 0 } indexes ? indexes.Min() : -1;

    private bool IsCommitRowInView(int index, double viewHeight) =>
        CommitFilesList.ContainerFromIndex(index) is { } container
        && container.TranslatePoint(default, CommitFilesList) is { } top
        && top.Y >= -0.5
        && top.Y + container.Bounds.Height <= viewHeight + 0.5;

    // After an expand: a selected file of the folder that is on screen. Else the folder.
    private ITreeRow CommitFocusTarget(RepoTabViewModel tab, FileFolderRow folder, bool expanded)
    {
        if (!expanded || tab.CommitFileRows is not { } rows)
        {
            return folder;
        }

        foreach (var index in CommitFilesList.Selection.SelectedIndexes.Order())
        {
            if (rows.RowAt(index) is not CommitFileRow file || !IsCommitRowInView(index, CommitFilesList.Bounds.Height))
            {
                continue;
            }

            for (var parent = tab.CommitRowParent(file); parent is not null; parent = tab.CommitRowParent(parent))
            {
                if (ReferenceEquals(parent, folder))
                {
                    return file;
                }
            }
        }

        return folder;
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
            FocusCommitRow(CommitFocusTarget(tab, folder, expanded));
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
            item.Click += (_, _) =>
            {
                ToggleCommitFolder(tab, folder, expand, withSubfolders: true);
                // Posted: the menu gives the focus back first.
                Dispatcher.UIThread.Post(() => FocusCommitRow(CommitFocusTarget(tab, folder, expand)));
            };
            flyout.Items.Add(item);
        }

        Add("Expand all", true, DisabledActionRules.ExpandAllBlockedReason(allExpanded));
        Add("Collapse all", false, DisabledActionRules.CollapseAllBlockedReason(allCollapsed));
    }
}
