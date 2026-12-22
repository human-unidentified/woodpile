using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Keeps the open Browse files windows. One window shows one repository at one ref.</summary>
internal sealed class RepoBrowserWindows
{
    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly MainWindowViewModel _settingsOwner;
    private readonly Dictionary<string, RepoBrowserWindow> _windows = new(KeyComparer);
    private readonly Dictionary<string, CacheEntry> _caches = new(KeyComparer);

    public RepoBrowserWindows(MainWindowViewModel settingsOwner)
    {
        _settingsOwner = settingsOwner;
    }

    public void Open(RepoTabViewModel tab, string? reference = null)
    {
        reference ??= tab.BrowserReference;
        var key = $"{tab.RepoPath}\n{reference}";
        if (_windows.TryGetValue(key, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        var cache = AcquireCache(tab.RepoPath);
        var viewModel = new RepoBrowserViewModel(tab.Session, cache, tab, tab.Title, reference, UiErrors.Failed);
        var window = new RepoBrowserWindow(viewModel, _settingsOwner.BrowserWindow, _windows.Count, _settingsOwner.SaveBrowserWindow);
        _windows[key] = window;
        var repoPath = tab.RepoPath;
        window.Closed += (_, _) =>
        {
            _windows.Remove(key);
            ReleaseCache(repoPath);
        };
        window.Show();
        App.FireAndForget(viewModel.InitializeAsync(), "Browse files");
    }

    private RepoTreeCache AcquireCache(string repoPath)
    {
        if (!_caches.TryGetValue(repoPath, out var entry))
        {
            entry = new CacheEntry();
            _caches[repoPath] = entry;
        }

        entry.Users++;
        return entry.Cache;
    }

    private void ReleaseCache(string repoPath)
    {
        if (_caches.TryGetValue(repoPath, out var entry) && --entry.Users <= 0)
        {
            entry.Cache.Clear();
            _caches.Remove(repoPath);
        }
    }

    public void CloseAll()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.Close();
        }
    }

    private sealed class CacheEntry
    {
        public RepoTreeCache Cache { get; } = new();

        public int Users { get; set; }
    }
}
