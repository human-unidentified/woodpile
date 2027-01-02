namespace Woodpile.App.ViewModels;

/// <summary>Tracks windows and their shared per-worktree caches on the UI thread.</summary>
public sealed class BrowserWindowRegistry<TWindow> where TWindow : class
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly Dictionary<Key, TWindow> _windows = new(new KeyComparer());
    private readonly Dictionary<TWindow, Key> _keys = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Key> _pending = new(new KeyComparer());
    private readonly Dictionary<string, CacheEntry> _caches = new(PathComparer);

    public int Count => _windows.Count;

    public int CacheCount => _caches.Count;

    public IReadOnlyList<TWindow> Snapshot() => _windows.Values.ToList();

    public bool TryGet(string repoPath, string reference, out TWindow window) =>
        _windows.TryGetValue(KeyOf(repoPath, reference), out window!);

    public TWindow Add(string repoPath, string reference, Func<RepoTreeCache, int, TWindow> create)
    {
        var key = KeyOf(repoPath, reference);
        if (_windows.ContainsKey(key) || !_pending.Add(key))
        {
            throw new InvalidOperationException("A window for this repository and ref is already open.");
        }

        if (!_caches.TryGetValue(key.RepoPath, out var entry))
        {
            entry = new CacheEntry();
            _caches.Add(key.RepoPath, entry);
        }

        entry.Users++;
        try
        {
            var window = create(entry.Cache, _windows.Count);
            if (!_keys.TryAdd(window, key))
            {
                throw new InvalidOperationException("This window is already registered.");
            }

            _windows.Add(key, window);
            return window;
        }
        catch
        {
            Release(key.RepoPath);
            throw;
        }
        finally
        {
            _pending.Remove(key);
        }
    }

    /// <summary>Moves an existing registration without changing its cache ownership.</summary>
    public bool TryRekey(TWindow window, string reference, out TWindow? existing)
    {
        existing = null;
        if (!_keys.TryGetValue(window, out var oldKey))
        {
            return false;
        }

        var newKey = new Key(oldKey.RepoPath, reference);
        if (_windows.TryGetValue(newKey, out var found))
        {
            existing = found;
            return ReferenceEquals(window, found);
        }

        if (_pending.Contains(newKey))
        {
            return false;
        }

        _windows.Remove(oldKey);
        _windows.Add(newKey, window);
        _keys[window] = newKey;
        return true;
    }

    public void Remove(TWindow window)
    {
        if (_keys.Remove(window, out var key))
        {
            _windows.Remove(key);
            Release(key.RepoPath);
        }
    }

    public void Remove(string repoPath, string reference)
    {
        if (TryGet(repoPath, reference, out var window))
        {
            Remove(window);
        }
    }

    private void Release(string repoPath)
    {
        if (_caches.TryGetValue(repoPath, out var entry) && --entry.Users == 0)
        {
            entry.Cache.Clear();
            _caches.Remove(repoPath);
        }
    }

    private static Key KeyOf(string repoPath, string reference) =>
        new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath)), reference);

    private readonly record struct Key(string RepoPath, string Reference);

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        public bool Equals(Key x, Key y) =>
            PathComparer.Equals(x.RepoPath, y.RepoPath) &&
            StringComparer.Ordinal.Equals(x.Reference, y.Reference);

        public int GetHashCode(Key key) =>
            HashCode.Combine(PathComparer.GetHashCode(key.RepoPath), StringComparer.Ordinal.GetHashCode(key.Reference));
    }

    private sealed class CacheEntry
    {
        public RepoTreeCache Cache { get; } = new();

        public int Users { get; set; }
    }
}
