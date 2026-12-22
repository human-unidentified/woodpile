namespace Woodpile.App.ViewModels;

/// <summary>
/// The open Browse files windows, one per repository and ref, and the tree cache of each repository.
/// A cache lives while at least one window of its repository is open.
/// </summary>
public sealed class BrowserWindowRegistry<TWindow> where TWindow : class
{
    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly Dictionary<string, TWindow> _windows = new(KeyComparer);
    private readonly Dictionary<string, CacheEntry> _caches = new(KeyComparer);

    public int Count => _windows.Count;

    public int CacheCount => _caches.Count;

    public IReadOnlyList<TWindow> Snapshot() => _windows.Values.ToList();

    public bool TryGet(string repoPath, string reference, out TWindow window) =>
        _windows.TryGetValue(KeyOf(repoPath, reference), out window!);

    /// <summary>Creates and registers a window. The factory gets the shared cache and the number of open windows.</summary>
    public TWindow Add(string repoPath, string reference, Func<RepoTreeCache, int, TWindow> create)
    {
        if (_windows.ContainsKey(KeyOf(repoPath, reference)))
        {
            throw new InvalidOperationException("A window for this repository and ref is already open.");
        }

        if (!_caches.TryGetValue(repoPath, out var entry))
        {
            entry = new CacheEntry();
            _caches[repoPath] = entry;
        }

        entry.Users++;
        TWindow window;
        try
        {
            window = create(entry.Cache, _windows.Count);
        }
        catch
        {
            Release(repoPath);
            throw;
        }

        _windows[KeyOf(repoPath, reference)] = window;
        return window;
    }

    public void Remove(string repoPath, string reference)
    {
        if (_windows.Remove(KeyOf(repoPath, reference)))
        {
            Release(repoPath);
        }
    }

    private void Release(string repoPath)
    {
        if (_caches.TryGetValue(repoPath, out var entry) && --entry.Users <= 0)
        {
            entry.Cache.Clear();
            _caches.Remove(repoPath);
        }
    }

    private static string KeyOf(string repoPath, string reference) => $"{repoPath}\n{reference}";

    private sealed class CacheEntry
    {
        public RepoTreeCache Cache { get; } = new();

        public int Users { get; set; }
    }
}
