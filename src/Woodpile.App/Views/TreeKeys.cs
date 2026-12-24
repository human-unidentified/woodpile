using Avalonia.Input;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>What the keys Left, Right and Enter do in a tree list. The list then does it in its own way.</summary>
public static class TreeKeys
{
    /// <returns>The action and its row: the folder to expand or collapse, or the row to select.</returns>
    public static (TreeKeyAction Action, T Row) ActionFor<T>(TreeRowsSource<T> rows, T row, Key key)
        where T : class, ITreeRow
    {
        var isFolder = row is IExpandableRow { IsFolder: true };
        var isOpen = isFolder && ((IExpandableRow)row).IsExpanded;
        return key switch
        {
            Key.Enter or Key.Left when isOpen => (TreeKeyAction.Collapse, row),
            Key.Enter or Key.Right when isFolder && !isOpen => (TreeKeyAction.Expand, row),
            Key.Right when isOpen && rows.IndexOf(row) is var index and >= 0 && rows.CountBelow(index) > 0 =>
                (TreeKeyAction.Select, rows.RowAt(index + 1)),
            Key.Left when rows.ParentOf(row) is { } parent => (TreeKeyAction.Select, parent),
            _ => (TreeKeyAction.None, row),
        };
    }
}
