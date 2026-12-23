namespace Woodpile.Git.Ops;

/// <summary>
/// Paths that git reported as ignored. A folder covers everything under it. Paths are relative and use "/".
/// </summary>
public sealed class IgnoredPathFilter
{
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pathsAndParents = new(StringComparer.Ordinal);

    public bool IsEmpty => _paths.Count == 0;

    public void Add(string path)
    {
        _paths.Add(path);
        _pathsAndParents.UnionWith(PartsOf(path));
    }

    /// <summary>The path itself or the folder above it that is in the list.</summary>
    public string? FindCovering(string path) => PartsOf(path).FirstOrDefault(_paths.Contains);

    /// <summary>True when the path itself or a path under it is in the list.</summary>
    public bool HasPathAtOrUnder(string path) => _pathsAndParents.Contains(path);

    /// <summary>"a/b/c" gives "a", "a/b" and "a/b/c".</summary>
    public static IEnumerable<string> PartsOf(string path)
    {
        for (var separator = path.IndexOf('/'); separator >= 0; separator = path.IndexOf('/', separator + 1))
        {
            yield return path[..separator];
        }

        if (!path.EndsWith('/'))
        {
            yield return path;
        }
    }
}
