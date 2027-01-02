namespace Woodpile.App.ViewModels;

/// <summary>Orders Browse files requests so an older request cannot override a newer one.</summary>
internal sealed class BrowserRequestVersions
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly object _gate = new();
    private readonly Dictionary<(string RepoPath, string Reference), long> _latest = new(new KeyComparer());
    private long _next;

    public long Reserve()
    {
        lock (_gate)
        {
            return ++_next;
        }
    }

    public bool TryAccept(string repoPath, string reference, long version)
    {
        lock (_gate)
        {
            var key = KeyOf(repoPath, reference);
            if (_latest.TryGetValue(key, out var latest) && latest > version)
            {
                return false;
            }

            _latest[key] = version;
            return true;
        }
    }

    public bool CanReroute(
        string repoPath,
        string reference,
        long version,
        bool sourceWindowOpen,
        bool tabClosed)
    {
        if (tabClosed || !sourceWindowOpen)
        {
            return false;
        }

        lock (_gate)
        {
            return !_latest.TryGetValue(KeyOf(repoPath, reference), out var latest) || latest <= version;
        }
    }

    private static (string RepoPath, string Reference) KeyOf(string repoPath, string reference) =>
        (Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath)), reference);

    private sealed class KeyComparer : IEqualityComparer<(string RepoPath, string Reference)>
    {
        public bool Equals((string RepoPath, string Reference) x, (string RepoPath, string Reference) y) =>
            PathComparer.Equals(x.RepoPath, y.RepoPath)
            && StringComparer.Ordinal.Equals(x.Reference, y.Reference);

        public int GetHashCode((string RepoPath, string Reference) key) =>
            HashCode.Combine(PathComparer.GetHashCode(key.RepoPath), StringComparer.Ordinal.GetHashCode(key.Reference));
    }
}
