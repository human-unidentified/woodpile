namespace Woodpile.App.ViewModels;

/// <summary>
/// The rows of a changed-files list. All rows are built once. A closed folder
/// only takes its rows out of <see cref="Rows"/>, so the other rows stay the same objects.
/// </summary>
public class FileListTree<T>
    where T : notnull
{
    private readonly List<ITreeRow> _all = [];
    private readonly Dictionary<ITreeRow, FileTreeEntry<T>> _entries = [];
    private readonly Dictionary<T, int> _order = [];
    private readonly ISet<string> _collapsed;

    /// <param name="collapsed">Keys of the closed folders. The tree keeps it up to date.</param>
    /// <param name="isStaged">The list of Changes. Null for a list without check boxes.</param>
    protected FileListTree(
        IReadOnlyList<T> files,
        Func<T, string> pathOf,
        Func<T, string, int, ITreeRow> fileRow,
        bool asTree,
        ISet<string> collapsed,
        bool? isStaged)
    {
        _collapsed = collapsed;
        Files = files;
        foreach (var entry in FileTreeBuilder.Build(files, pathOf, _ => true, asTree))
        {
            ITreeRow row;
            if (entry.Kind == FileTreeEntryKind.Folder)
            {
                row = new FileFolderRow(
                    entry.FolderKey!, entry.Label, entry.Depth, entry.FileCount, !collapsed.Contains(entry.FolderKey!), isStaged);
            }
            else
            {
                row = fileRow(entry.Item!, entry.Label, entry.Depth);
                _order.TryAdd(entry.Item!, _order.Count);
            }

            _all.Add(row);
            _entries.Add(row, entry);
        }

        Rows.Replace(VisibleRows(0, _all.Count));
    }

    public IReadOnlyList<T> Files { get; }

    public TreeRowsSource<ITreeRow> Rows { get; } = new();

    /// <summary>The files of the rows, without repeats, in list order. A folder gives all files below it.</summary>
    public IReadOnlyList<T> FilesOf(IEnumerable<ITreeRow> rows) =>
        FileTreeBuilder.ResolveSelection(rows.Where(_entries.ContainsKey).Select(row => _entries[row]))
            .OrderBy(file => _order[file])
            .ToList();

    /// <summary>The file rows of the files. It opens the folders that hide one of them.</summary>
    public IReadOnlyList<ITreeRow> RowsFor(IReadOnlyCollection<T> files)
    {
        var wanted = files.ToHashSet();
        var rows = new List<ITreeRow>();
        var parents = new List<FileFolderRow>();
        var changed = false;
        foreach (var row in _all)
        {
            parents.RemoveAll(parent => parent.Depth >= row.Depth);
            if (row is FileFolderRow folder)
            {
                parents.Add(folder);
            }
            else if (wanted.Contains(_entries[row].Item!))
            {
                rows.Add(row);
                foreach (var parent in parents.Where(parent => !parent.IsExpanded))
                {
                    parent.IsExpanded = true;
                    _collapsed.Remove(parent.FolderKey);
                    changed = true;
                }
            }
        }

        if (changed)
        {
            Rows.Replace(VisibleRows(0, _all.Count));
        }

        return rows;
    }

    /// <param name="withSubfolders">Also change all folders inside the folder.</param>
    public void SetExpanded(FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        var index = Rows.IndexOf(folder);
        if (index < 0)
        {
            return;
        }

        var (start, end) = Subtree(folder);
        Rows.RemoveRange(index + 1, Rows.CountBelow(index));
        foreach (var row in _all.Skip(start).Take(withSubfolders ? end - start : 1).OfType<FileFolderRow>())
        {
            row.IsExpanded = expanded;
            if (expanded)
            {
                _collapsed.Remove(row.FolderKey);
            }
            else
            {
                _collapsed.Add(row.FolderKey);
            }
        }

        if (folder.IsExpanded)
        {
            Rows.InsertRange(index + 1, VisibleRows(start + 1, end));
        }
    }

    /// <summary>Whether the folder and all folders inside it are open, or all are closed.</summary>
    public (bool AllExpanded, bool AllCollapsed) Expansion(FileFolderRow folder)
    {
        var (start, end) = Subtree(folder);
        var folders = _all.Skip(start).Take(end - start).OfType<FileFolderRow>().ToList();
        return (folders.All(row => row.IsExpanded), folders.All(row => !row.IsExpanded));
    }

    /// <summary>
    /// The selection after a folder closed. A selected row that is now hidden gives its place to the folder,
    /// so the list never has a selected row that the user cannot see.
    /// </summary>
    public IReadOnlyList<ITreeRow> VisibleSelection(IReadOnlyList<ITreeRow> selected, FileFolderRow closed)
    {
        var visible = Rows.Cast<ITreeRow>().ToHashSet();
        if (selected.All(visible.Contains))
        {
            return selected;
        }

        var kept = selected.Where(visible.Contains).Append(closed).ToHashSet();
        return Rows.Cast<ITreeRow>().Where(kept.Contains).ToList();
    }

    public ITreeRow? ParentOf(ITreeRow row)
    {
        for (var i = Rows.IndexOf(row) - 1; i >= 0; i--)
        {
            if (Rows.RowAt(i).Depth < row.Depth)
            {
                return Rows.RowAt(i);
            }
        }

        return null;
    }

    private (int Start, int End) Subtree(FileFolderRow folder)
    {
        var start = _all.IndexOf(folder);
        var end = start + 1;
        while (end < _all.Count && _all[end].Depth > folder.Depth)
        {
            end++;
        }

        return (start, end);
    }

    private List<ITreeRow> VisibleRows(int start, int end)
    {
        var rows = new List<ITreeRow>();
        var closedDepth = int.MaxValue;
        for (var i = start; i < end; i++)
        {
            var row = _all[i];
            if (row.Depth > closedDepth)
            {
                continue;
            }

            closedDepth = row is FileFolderRow { IsExpanded: false } ? row.Depth : int.MaxValue;
            rows.Add(row);
        }

        return rows;
    }
}
