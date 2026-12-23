using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private sealed record ChangeListView(ListBox List, Vector Offset, (string Key, bool IsFolder)? Focused);

    private List<ChangeListView>? _changeListViews;

    // Clicks and key presses in this window.
    private int _userInputCount;

    // A modifier alone does nothing, so it does not count.
    private void OnAnyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            _userInputCount++;
        }
    }

    private ListBox ChangesList(bool isStaged) => isStaged ? StagedChangesList : UnstagedChangesList;

    private TreeList? ChangeTree(RepoTabViewModel tab, bool isStaged) =>
        (isStaged ? tab.StagedRows : tab.UnstagedRows) is not { } rows
            ? null
            : new TreeList(
                ChangesList(isStaged),
                rows,
                row => tab.ChangeRowParent(row, isStaged),
                tab.SetChangeFolderExpanded,
                tab.ChangeFolderExpansion,
                row => SelectSingleChangeRow(tab, isStaged, row));

    private void SelectSingleChangeRow(RepoTabViewModel tab, bool isStaged, ITreeRow row)
    {
        tab.SelectChangeRows(isStaged, [row], row);
        ApplyChangeSelection(tab);
    }

    private void OnChangesListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingChangeSelection
            || sender is not ListBox { ItemsSource: TreeRowsSource<ITreeRow> rows } list
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            || tab.IsApplyingStatus
            || tab.IsChangingChangeRows
            // A tab switch changes the items of the list before the window moves to the new tab.
            // The selection events of that moment belong to neither tab.
            || !ReferenceEquals(tab, _historySelectionTab))
        {
            return;
        }

        _syncingChangeSelection = true;
        try
        {
            var isStaged = ReferenceEquals(list, StagedChangesList);
            var selected = list.Selection.SelectedIndexes.Select(rows.RowAt).ToList();
            if (selected.Count > 0)
            {
                ChangesList(!isStaged).UnselectAll();
            }

            tab.SelectChangeRows(isStaged, selected, e.AddedItems.OfType<ITreeRow>().LastOrDefault());
        }
        finally
        {
            _syncingChangeSelection = false;
        }
    }

    /// <summary>Shows the selection of the tab in the two lists. An action must never use a row that does not look selected.</summary>
    private void ApplyChangeSelection(RepoTabViewModel tab)
    {
        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return;
        }

        _syncingChangeSelection = true;
        try
        {
            var isStaged = tab.IsStagedSelected;
            ChangesList(!isStaged).UnselectAll();
            var list = ChangesList(isStaged);
            if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows)
            {
                return;
            }

            var wanted = tab.SelectedChangeRows.ToHashSet();
            var selection = list.Selection;
            if (selection.SelectedIndexes.Select(rows.RowAt).ToHashSet().SetEquals(wanted))
            {
                return;
            }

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
            _syncingChangeSelection = false;
        }
    }

    private void OnChangeRowsChanging()
    {
        var focused = GetFocusedControl();
        _changeListViews = [.. new[] { StagedChangesList, UnstagedChangesList }.Select(list => new ChangeListView(
            list,
            list.Scroll?.Offset ?? default,
            focused is not null && IsWithin(focused, list) && FocusedChangeRow() is { } row
                ? (row.Key, row is FileFolderRow)
                : null))];
    }

    private void OnChangeRowsChanged()
    {
        if (_historySelectionTab is not { } tab)
        {
            return;
        }

        var rebuilt = _changeListViews is not null;
        _changeListViews = null;
        ApplyChangeSelection(tab);
        var list = ChangesList(tab.IsStagedSelected);
        // A switch between tree and list keeps the selected row visible.
        if (rebuilt && list.Selection.SelectedIndexes is { Count: > 0 } indexes)
        {
            list.UpdateLayout();
            list.ScrollIntoView(indexes.Min());
        }
    }

    // A status refresh keeps the scroll offset and the focus of each list.
    private void RestoreChangeListViews()
    {
        if (_changeListViews is not { } views)
        {
            return;
        }

        _changeListViews = null;
        foreach (var view in views)
        {
            view.List.UpdateLayout();
            if (view.Focused is { } focused && view.List.ItemsSource is TreeRowsSource<ITreeRow> rows && CanTakeFocus(view.List))
            {
                var index = Enumerable.Range(0, rows.Count)
                    .Where(i => rows.RowAt(i).Key == focused.Key && rows.RowAt(i) is FileFolderRow == focused.IsFolder)
                    .DefaultIfEmpty(view.List.Selection.SelectedIndexes is { Count: > 0 } selected ? selected.Min() : -1)
                    .First();
                if (index >= 0)
                {
                    view.List.ScrollIntoView(index);
                    view.List.UpdateLayout();
                    view.List.ContainerFromIndex(index)?.Focus(NavigationMethod.Unspecified);
                }
            }

            if (view.List.Scroll is { } scroll)
            {
                scroll.Offset = new Vector(scroll.Offset.X, view.Offset.Y);
            }
        }
    }

    // A refresh while the dialog is open builds new rows. The control that had the focus then shows another row.
    private async Task<bool> AskKeepingRowFocusAsync(ConfirmDialog dialog)
    {
        var list = new[] { StagedChangesList, UnstagedChangesList }
            .FirstOrDefault(candidate => GetFocusedControl() is { } focused && IsWithin(focused, candidate));
        var key = list is null ? null : FocusedChangeRow()?.Key;
        var rows = list?.ItemsSource;
        var confirm = await dialog.ShowDialog<bool>(this);
        if (!confirm && list is not null && !ReferenceEquals(rows, list.ItemsSource))
        {
            // Posted: the closed dialog gives the focus back first.
            Dispatcher.UIThread.Post(() => FocusSelectedRow(list, key), DispatcherPriority.Background);
        }

        return confirm;
    }

    private static void FocusSelectedRow(ListBox list, string? key)
    {
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> rows || list.Selection.SelectedIndexes.Count == 0)
        {
            return;
        }

        var index = list.Selection.SelectedIndexes
            .OrderBy(i => rows.RowAt(i).Key == key ? 0 : 1)
            .ThenBy(i => i)
            .First();
        list.ScrollIntoView(index);
        list.UpdateLayout();
        list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
    }

    // The focus moved to another control while git ran: leave it there.
    private bool CanTakeFocus(ListBox list) =>
        GetFocusedControl() is not { } current
        || current is TopLevel
        || !current.IsAttachedToVisualTree()
        || IsWithin(current, list);

    private ITreeRow? FocusedChangeRow()
    {
        for (Visual? visual = GetFocusedControl(); visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem { DataContext: ITreeRow row })
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>
    /// The files that an action in Changes uses: the files of the selected rows. Every action takes its
    /// files from this method. A folder gives all its files in its list.
    /// </summary>
    /// <param name="orFocused">With no selection, use the row with the keyboard focus.</param>
    private (IReadOnlyList<FileChangeItem> Files, bool HasFolder) ActionFiles(RepoTabViewModel tab, bool orFocused = false)
    {
        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return ([], false);
        }

        foreach (var isStaged in new[] { true, false })
        {
            var list = ChangesList(isStaged);
            if (list.ItemsSource is TreeRowsSource<ITreeRow> rows && list.Selection.SelectedIndexes.Count > 0)
            {
                var selected = list.Selection.SelectedIndexes.Select(rows.RowAt).ToList();
                return (tab.ChangeFilesOf(isStaged, selected), selected.OfType<FileFolderRow>().Any());
            }
        }

        return orFocused && FocusedChangeRow() is { } row && ListOfRow(row) is { } side
            ? (tab.ChangeFilesOf(side, [row]), row is FileFolderRow)
            : ([], false);
    }

    /// <summary>True for a row of Staged, false for a row of Unstaged, null for a row of another list.</summary>
    private static bool? ListOfRow(ITreeRow row) => row switch
    {
        ChangeFileRow file => file.File.IsStaged,
        FileFolderRow folder => folder.IsStaged,
        _ => null,
    };

    private async void OnChangeToggleStageClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab }
                || sender is not CheckBox { DataContext: ITreeRow row } box
                || ListOfRow(row) is not { } isStaged)
            {
                return;
            }

            // The box shows the list of the row. A refresh with no change keeps the row.
            box.SetCurrentValue(ToggleButton.IsCheckedProperty, isStaged);
            var selected = ActionFiles(tab).Files;
            var files = ChangesList(isStaged).SelectedItems?.Contains(row) == true && selected.Count > 1
                ? selected
                : tab.ChangeFilesOf(isStaged, [row]);
            await ToggleStageAndFocusNextAsync(tab, files, keepSelection: true);
        }, "Update staging");
    }

    private void OnChangeFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not ListBox list
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var isStaged = ReferenceEquals(list, StagedChangesList);
        var row = FindContextItem(e.Source, tab.IsStagedSelected == isStaged ? tab.SelectedChangeRows.FirstOrDefault() : null);
        if (row is null)
        {
            return;
        }

        e.Handled = true;
        if (tab.IsStagedSelected != isStaged || !tab.SelectedChangeRows.Contains(row))
        {
            SelectSingleChangeRow(tab, isStaged, row);
        }

        if (tab.SelectedChangeRows is [ChangeFileRow { File: var file }])
        {
            ShowFileContextMenu(list, tab, file.Path, viewModel, file);
        }
        else
        {
            var folder = tab.SelectedChangeRows is [FileFolderRow only] ? only : null;
            ShowMultiChangeContextMenu(list, tab, tab.SelectedChanges, folder);
        }
    }
}
