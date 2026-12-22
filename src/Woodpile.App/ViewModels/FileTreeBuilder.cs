namespace Woodpile.App.ViewModels;

/// <summary>Builds the visible rows of a changed-files list. Paths use '/'. A path ending in '/' is an untracked folder and stays one leaf.</summary>
public static class FileTreeBuilder
{
    public static IReadOnlyList<FileTreeEntry<T>> Build<T>(
        IReadOnlyList<T> items,
        Func<T, string> pathOf,
        Func<string, bool> isExpanded,
        bool asTree)
    {
        var entries = new List<FileTreeEntry<T>>(items.Count);
        if (!asTree)
        {
            foreach (var item in items)
            {
                entries.Add(FileEntry(item, pathOf(item), 0));
            }

            return entries;
        }

        var root = new Node<T>(string.Empty, string.Empty);
        foreach (var item in items)
        {
            var path = pathOf(item);
            var isFolderLeaf = path.EndsWith('/');
            var segments = (isFolderLeaf ? path[..^1] : path).Split('/');
            var node = root;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                node = node.GetOrAddFolder(segments[i]);
            }

            node.Files.Add((isFolderLeaf ? segments[^1] + "/" : segments[^1], item));
        }

        Visit(root, 0, true);
        return entries;

        List<T> Visit(Node<T> parent, int depth, bool visible)
        {
            var below = new List<T>();
            var folders = parent.Folders.Values.Select(Compress)
                .OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Label, StringComparer.Ordinal);
            foreach (var (label, folder) in folders)
            {
                var expanded = visible && isExpanded(folder.Path);
                var index = entries.Count;
                if (visible)
                {
                    entries.Add(null!);
                }

                var files = Visit(folder, depth + 1, expanded);
                if (visible)
                {
                    entries[index] = new FileTreeEntry<T>(
                        FileTreeEntryKind.Folder, label, depth, default, folder.Path, files.Count, expanded, files);
                }

                below.AddRange(files);
            }

            foreach (var (label, item) in SortedFiles(parent))
            {
                if (visible)
                {
                    entries.Add(FileEntry(item, label, depth));
                }

                below.Add(item);
            }

            return below;
        }

        static (string Label, Node<T> Folder) Compress(Node<T> folder)
        {
            var label = folder.Name;
            while (folder.Files.Count == 0 && folder.Folders.Count == 1)
            {
                folder = folder.Folders.Values.First();
                label += "/" + folder.Name;
            }

            return (label, folder);
        }

        static IEnumerable<(string Label, T Item)> SortedFiles(Node<T> folder) =>
            folder.Files.OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Label, StringComparer.Ordinal);
    }

    public static IReadOnlyList<T> FilesUnder<T>(IReadOnlyList<FileTreeEntry<T>> entries, string folderKey)
    {
        foreach (var entry in entries)
        {
            if (entry.Kind == FileTreeEntryKind.Folder && entry.FolderKey == folderKey)
            {
                return entry.Files;
            }
        }

        return [];
    }

    public static IReadOnlyList<T> ResolveSelection<T>(IEnumerable<FileTreeEntry<T>> selectedRows)
    {
        var result = new List<T>();
        var seen = new HashSet<T>();
        foreach (var row in selectedRows)
        {
            if (row.Kind == FileTreeEntryKind.File)
            {
                if (seen.Add(row.Item!))
                {
                    result.Add(row.Item!);
                }

                continue;
            }

            foreach (var file in row.Files)
            {
                if (seen.Add(file))
                {
                    result.Add(file);
                }
            }
        }

        return result;
    }

    private static FileTreeEntry<T> FileEntry<T>(T item, string label, int depth) =>
        new(FileTreeEntryKind.File, label, depth, item, null, 0, false, []);

    private sealed class Node<T>(string name, string path)
    {
        public string Name { get; } = name;

        public string Path { get; } = path;

        public Dictionary<string, Node<T>> Folders { get; } = new(StringComparer.Ordinal);

        public List<(string Label, T Item)> Files { get; } = [];

        public Node<T> GetOrAddFolder(string segment)
        {
            if (!Folders.TryGetValue(segment, out var folder))
            {
                folder = new Node<T>(segment, Path.Length == 0 ? segment : Path + "/" + segment);
                Folders.Add(segment, folder);
            }

            return folder;
        }
    }
}
