namespace Woodpile.App.ViewModels;

/// <summary>Builds the visible rows of a sidebar ref section. Folder keys look like <c>heads/feature/x</c>.</summary>
public static class RefTreeBuilder
{
    public static IReadOnlyList<RefTreeRow> Build(
        IEnumerable<string> names,
        RefTreeSection section,
        bool asTree,
        string filter,
        IReadOnlySet<string> currentNames,
        Func<string, bool?> savedExpanded,
        IReadOnlySet<string>? collapsedWhileFiltering = null)
    {
        var filtering = filter.Length > 0;
        var leaves = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (name.Length == 0 || !seen.Add(name))
            {
                continue;
            }

            if (filtering && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            leaves.Add(name);
        }

        var rows = new List<RefTreeRow>(leaves.Count);
        if (!asTree)
        {
            leaves.Sort(CompareNames);
            foreach (var name in leaves)
            {
                rows.Add(LeafRow(name, name, 0));
            }

            return rows;
        }

        var root = new Node(string.Empty, string.Empty);
        foreach (var name in leaves)
        {
            var node = root;
            var segments = name.Split('/');
            for (var i = 0; i < segments.Length - 1; i++)
            {
                node = node.GetOrAddFolder(segments[i]);
            }

            node.Leaves.Add(name);
        }

        Flatten(root, 0);
        return rows;

        void Flatten(Node parent, int depth)
        {
            foreach (var folder in parent.Folders.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(f => f.Name, StringComparer.Ordinal))
            {
                var key = KeyOf(section, folder.Path);
                var expanded = filtering
                    ? collapsedWhileFiltering is null || !collapsedWhileFiltering.Contains(key)
                    : savedExpanded(key) ?? DefaultExpanded(section, folder.Path);
                var containsCurrent = !expanded && folder.ContainsAny(currentNames);
                rows.Add(new RefTreeRow(RefTreeRowKind.Folder, folder.Name, null, key, depth, expanded, containsCurrent));
                if (expanded)
                {
                    Flatten(folder, depth + 1);
                }
            }

            parent.Leaves.Sort(CompareNames);
            foreach (var name in parent.Leaves)
            {
                rows.Add(LeafRow(name, name[(name.LastIndexOf('/') + 1)..], depth));
            }
        }

        RefTreeRow LeafRow(string fullName, string label, int depth) =>
            new(RefTreeRowKind.Leaf, label, fullName, null, depth, false, false);
    }

    public static IReadOnlyList<string> FolderKeysOf(string name, RefTreeSection section)
    {
        var keys = new List<string>();
        var index = name.IndexOf('/');
        while (index >= 0)
        {
            keys.Add(KeyOf(section, name[..index]));
            index = name.IndexOf('/', index + 1);
        }

        return keys;
    }

    /// <summary>The key of the folder and of every folder inside it that holds one of the names.</summary>
    public static IReadOnlyList<string> FolderKeysUnder(IEnumerable<string> names, RefTreeSection section, string folderPath)
    {
        var prefix = folderPath + "/";
        var keys = new HashSet<string>(StringComparer.Ordinal) { KeyOf(section, folderPath) };
        foreach (var name in names)
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var index = name.IndexOf('/', prefix.Length);
            while (index >= 0)
            {
                keys.Add(KeyOf(section, name[..index]));
                index = name.IndexOf('/', index + 1);
            }
        }

        return [.. keys];
    }

    public static bool DefaultExpanded(RefTreeSection section, string folderPath) => section switch
    {
        RefTreeSection.Heads => true,
        RefTreeSection.Remotes => !folderPath.Contains('/'),
        _ => false,
    };

    private static string KeyOf(RefTreeSection section, string folderPath) =>
        (section switch
        {
            RefTreeSection.Heads => "heads/",
            RefTreeSection.Remotes => "remotes/",
            _ => "tags/",
        }) + folderPath;

    private static int CompareNames(string a, string b)
    {
        var byLabel = StringComparer.OrdinalIgnoreCase.Compare(a, b);
        return byLabel != 0 ? byLabel : StringComparer.Ordinal.Compare(a, b);
    }

    private sealed class Node(string name, string path)
    {
        public string Name { get; } = name;

        public string Path { get; } = path;

        public Dictionary<string, Node> Folders { get; } = new(StringComparer.Ordinal);

        public List<string> Leaves { get; } = [];

        public Node GetOrAddFolder(string segment)
        {
            if (!Folders.TryGetValue(segment, out var folder))
            {
                folder = new Node(segment, Path.Length == 0 ? segment : Path + "/" + segment);
                Folders.Add(segment, folder);
            }

            return folder;
        }

        public bool ContainsAny(IReadOnlySet<string> names) =>
            Leaves.Any(names.Contains) || Folders.Values.Any(f => f.ContainsAny(names));
    }
}
