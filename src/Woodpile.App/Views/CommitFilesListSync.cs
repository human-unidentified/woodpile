using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

// Keeps a commit file list in step with the selection and the scroll place of its view model.
internal sealed class CommitFilesListSync(ListBox list, Func<CommitDetailsViewModel?> details)
{
    private bool _syncingCommitSelection;

    public void OnSelectionChanged()
    {
        if (_syncingCommitSelection
            || list.ItemsSource is not TreeRowsSource<ITreeRow> rows
            || details() is not { } commit)
        {
            return;
        }

        var selected = list.Selection.SelectedIndexes.Select(rows.RowAt).ToList();
        commit.SetSelectedCommitRows(selected, list.SelectedItem as ITreeRow);
    }

    public void ApplySelection()
    {
        if (details() is not { CommitFileRows: { } rows } commit
            || !ReferenceEquals(list.ItemsSource, rows))
        {
            return;
        }

        var wanted = commit.SelectedCommitRows.ToHashSet();
        var selection = list.Selection;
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

    public void OnRowsClearing()
    {
        if (details() is { } commit && list.Scroll is { } scroll)
        {
            commit.CommitListOffset = scroll.Offset.Y;
        }
    }

    public void ShowRows(double? offset, bool reveal)
    {
        if (details() is not { CommitFileRows: { } rows }
            || !ReferenceEquals(list.ItemsSource, rows))
        {
            return;
        }

        // The list keeps the offset of the rows that it showed before.
        list.UpdateLayout();
        if (offset is { } y && list.Scroll is { } scroll)
        {
            scroll.Offset = new Vector(scroll.Offset.X, y);
            list.UpdateLayout();
        }

        if (reveal && FirstSelectedIndex() is var index and >= 0)
        {
            list.ScrollIntoView(index);
        }
    }

    // The commit header can grow after the list is shown, for example when its buttons appear.
    public void OnSizeChanged(object? _, SizeChangedEventArgs e)
    {
        var before = e.PreviousSize.Height;
        if (e.NewSize.Height >= before && before > 0)
        {
            return;
        }

        var index = FirstSelectedIndex();
        if (index >= 0 && (before == 0 || MainWindow.IsRowInView(list, index, before)))
        {
            Dispatcher.UIThread.Post(() => list.ScrollIntoView(index));
        }
    }

    private int FirstSelectedIndex() =>
        list.Selection.SelectedIndexes is { Count: > 0 } indexes ? indexes.Min() : -1;
}
