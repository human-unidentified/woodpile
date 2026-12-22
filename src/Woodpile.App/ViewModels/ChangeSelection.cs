using System.Collections;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The selected files of one Changes list. The lists are virtual, so all methods work on items and never on row controls.
/// </summary>
public static class ChangeSelection
{
    public static List<FileChangeItem> InListOrder(IEnumerable items, IEnumerable? selected)
    {
        var set = selected?.OfType<FileChangeItem>().ToHashSet() ?? [];
        return items.OfType<FileChangeItem>().Where(set.Contains).ToList();
    }

    public static IEnumerable<int> IndexesOf(IEnumerable items, IEnumerable<FileChangeItem> selected)
    {
        var paths = selected.Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        return items.OfType<FileChangeItem>()
            .Select((item, index) => (item, index))
            .Where(row => paths.Contains(row.item.Path))
            .Select(row => row.index);
    }

    /// <summary>
    /// The multiple selection after a status refresh: the previously selected paths that are still in the same list.
    /// </summary>
    public static List<FileChangeItem> Restore(
        IReadOnlyList<FileChangeItem> previous,
        IReadOnlyList<FileChangeItem> staged,
        IReadOnlyList<FileChangeItem> unstaged)
    {
        if (previous.Count < 2)
        {
            return [];
        }

        var side = previous[0].IsStaged ? staged : unstaged;
        return IndexesOf(side, previous).Select(index => side[index]).ToList();
    }
}
