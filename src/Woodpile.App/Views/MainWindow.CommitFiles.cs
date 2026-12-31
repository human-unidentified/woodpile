using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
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
        tab.CommitDetails.SetSelectedCommitRows(selected, list.SelectedItem as ITreeRow);
    }

    private void OnCommitSelectionChanged() => ApplyCommitSelection();

    private void ApplyCommitSelection()
    {
        if (_historySelectionTab is not { } tab
            || tab.CommitDetails.CommitFileRows is not { } rows
            || !ReferenceEquals(CommitFilesList.ItemsSource, rows))
        {
            return;
        }

        var wanted = tab.CommitDetails.SelectedCommitRows.ToHashSet();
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
            tab.CommitDetails.CommitListOffset = scroll.Offset.Y;
        }
    }

    private void ShowCommitRows(double? offset, bool reveal)
    {
        if (_historySelectionTab is not { } tab
            || tab.CommitDetails.CommitFileRows is not { } rows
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
        if (index >= 0 && (before == 0 || IsRowInView(CommitFilesList, index, before)))
        {
            Dispatcher.UIThread.Post(() => CommitFilesList.ScrollIntoView(index));
        }
    }

    private int FirstSelectedCommitIndex() =>
        CommitFilesList.Selection.SelectedIndexes is { Count: > 0 } indexes ? indexes.Min() : -1;

    private async void OnCommitFilesKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = CommitTree(tab) is { } tree && HandleTreeKey(tree, e.Source, e.Key);
                return;
            }

            if (!e.KeyModifiers.HasFlag(PlatformModifier)
                || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                list.SelectAll();
                return;
            }

            if (e.Key == Key.C)
            {
                var paths = tab.CommitDetails.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await CopyTextAsync(string.Join(Environment.NewLine, paths));
                }
            }
        }, "Commit files");
    }
}
