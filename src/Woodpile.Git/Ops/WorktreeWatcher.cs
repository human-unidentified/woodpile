using System.IO;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Git.Ops;

public sealed class WorktreeWatcher : IDisposable
{
    private readonly string _worktreePath;
    private readonly FileLog? _log;
    private readonly FileSystemWatcher? _watcher;
    private readonly FileSystemWatcher? _indexWatcher;
    private readonly WorkingTreeChanges _workingChanges;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly EventPause _pause = new();
    private readonly object _gate = new();
    private bool _raise;
    private bool _disposed;

    /// <summary>With a runner, a change of an ignored path raises no event.</summary>
    public WorktreeWatcher(string worktreePath, GitRunner? runner = null, FileLog? log = null)
        : this(worktreePath, runner, WorkingTreeChanges.DefaultCheckLimit, TimeProvider.System, log)
    {
    }

    internal WorktreeWatcher(
        string worktreePath,
        GitRunner? runner,
        TimeSpan checkLimit,
        TimeProvider? time = null,
        FileLog? log = null)
    {
        _log = log;
        _time = time ?? TimeProvider.System;
        _worktreePath = Path.GetFullPath(worktreePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _timer = _time.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _workingChanges = new WorkingTreeChanges(_worktreePath, runner, Schedule, checkLimit, _time);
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

        // The index says which ignored files are tracked. Our own "git status" does not write it.
        if (FindGitDir(_worktreePath) is { } gitDir && (_indexWatcher = TryCreateWatcher(gitDir)) is not null)
        {
            _indexWatcher.IncludeSubdirectories = false;
            _indexWatcher.Filter = "index";
            _indexWatcher.Changed += (_, _) => ScheduleAlways();
            _indexWatcher.Created += (_, _) => ScheduleAlways();
            _indexWatcher.Renamed += (_, _) => ScheduleAlways();
            _indexWatcher.Error += OnError;
            _indexWatcher.EnableRaisingEvents = true;
        }
    }

    public event EventHandler? Activity;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer.Dispose();
        }

        _workingChanges.Dispose();
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }

        if (_indexWatcher is not null)
        {
            _indexWatcher.EnableRaisingEvents = false;
            _indexWatcher.Dispose();
        }
    }

    private static string? FindGitDir(string worktreePath)
    {
        const string prefix = "gitdir:";
        var path = Path.Combine(worktreePath, ".git");
        try
        {
            if (Directory.Exists(path))
            {
                return path;
            }

            // A linked worktree has a file here that names its git folder.
            var line = File.ReadLines(path).FirstOrDefault() ?? string.Empty;
            return line.StartsWith(prefix, StringComparison.Ordinal)
                ? Path.GetFullPath(line[prefix.Length..].Trim(), worktreePath)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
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
                // A build fills the default buffer, and then the paths of the events are lost.
                InternalBufferSize = 64 * 1024,
            };
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => HandleChange(e.FullPath, e.ChangeType);

    // Test seam (InternalsVisibleTo): tests deliver changes without a file system event.
    internal void HandleChange(string fullPath, WatcherChangeTypes change)
    {
        if (!IsIgnored(fullPath) && _workingChanges.Add(fullPath, change))
        {
            Schedule();
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        var added = !IsIgnored(e.FullPath) && _workingChanges.Add(e.FullPath, e.ChangeType);
        added |= !IsIgnored(e.OldFullPath) && _workingChanges.Add(e.OldFullPath, e.ChangeType);
        if (added)
        {
            Schedule();
        }
    }

    private void OnError(object sender, ErrorEventArgs e) => ScheduleAlways();

    private void ScheduleAlways()
    {
        lock (_gate)
        {
            _raise = true;
        }

        Schedule();
    }

    private bool IsIgnored(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        if (IsUnder(normalized, Path.Combine(_worktreePath, ".git"))
            || IsUnder(normalized, Path.Combine(_worktreePath, ".worktrees")))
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

            _timer.Change(TimeSpan.FromMilliseconds(_pause.Next(_time)), Timeout.InfiniteTimeSpan);
        }
    }

    private async void OnTimer(object? state)
    {
        try
        {
            bool raise;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _pause.Reset();
                raise = _raise;
                _raise = false;
            }

            if (raise)
            {
                _workingChanges.Clear();
            }

            if ((raise || await _workingChanges.TakeVisibleAsync().ConfigureAwait(false)) && !_disposed)
            {
                Activity?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void ReportError(Exception exception) => _log?.Error("app", $"Worktree watcher: {exception}");
}
