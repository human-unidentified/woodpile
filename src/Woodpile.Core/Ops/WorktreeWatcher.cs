using System.IO;

namespace Woodpile.Core.Ops;

public sealed class WorktreeWatcher : IDisposable
{
    private readonly string _worktreePath;
    private readonly FileSystemWatcher? _watcher;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private bool _disposed;

    public WorktreeWatcher(string worktreePath)
    {
        _worktreePath = Path.GetFullPath(worktreePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _watcher = TryCreateWatcher(_worktreePath);
        if (_watcher is not null)
        {
            _watcher.Changed += OnChanged;
            _watcher.Created += OnChanged;
            _watcher.Deleted += OnChanged;
            _watcher.Renamed += OnRenamed;
            _watcher.Error += OnError;
            _watcher.EnableRaisingEvents = true;
        }

        _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler? Activity;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Dispose();
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
    }

    private static FileSystemWatcher? TryCreateWatcher(string path)
    {
        try
        {
            return new FileSystemWatcher(path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsIgnored(e.FullPath))
        {
            Schedule();
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (!IsIgnored(e.FullPath) || !IsIgnored(e.OldFullPath))
        {
            Schedule();
        }
    }

    private void OnError(object sender, ErrorEventArgs e) => Schedule();

    private bool IsIgnored(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        if (IsUnder(normalized, Path.Combine(_worktreePath, ".git"))
            || IsUnder(normalized, Path.Combine(_worktreePath, ".worktrees")))
        {
            return true;
        }

        if (normalized.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var relative = Path.GetRelativePath(_worktreePath, normalized);
        return relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsUnder(string path, string directory) =>
        string.Equals(path, directory, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(directory + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private void Schedule()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _timer.Change(300, Timeout.Infinite);
        }
    }

    private void OnTimer(object? state)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        Activity?.Invoke(this, EventArgs.Empty);
    }
}
