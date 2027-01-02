using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Git.Ops;

public sealed class RepoWatcher : IDisposable
{
    private readonly string _repoPath;
    private readonly string _gitDir;
    private readonly string _worktreesRoot;
    private readonly string _modulesRoot;
    private readonly FileLog? _log;
    private readonly FileSystemWatcher? _workingWatcher;
    private readonly FileSystemWatcher? _gitWatcher;
    private readonly FileSystemWatcher? _commonWatcher;
    private readonly WorkingTreeChanges _workingChanges;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly EventPause _pause = new();
    private readonly object _gate = new();
    private RepoChangeKind _pending;
    private bool _disposed;

    /// <summary>With a runner, a change of an ignored path raises no event.</summary>
    public RepoWatcher(string repoPath, string gitDir, string? commonDir = null, GitRunner? runner = null, FileLog? log = null)
        : this(repoPath, gitDir, commonDir, runner, WorkingTreeChanges.DefaultCheckLimit, TimeProvider.System, log)
    {
    }

    internal RepoWatcher(
        string repoPath,
        string gitDir,
        string? commonDir,
        GitRunner? runner,
        TimeSpan checkLimit,
        TimeProvider? time = null,
        FileLog? log = null)
    {
        _log = log;
        _time = time ?? TimeProvider.System;
        _repoPath = Path.GetFullPath(repoPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _gitDir = Path.GetFullPath(gitDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Events can arrive as soon as a watcher is enabled, so the timer exists first.
        _timer = _time.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _workingChanges = new WorkingTreeChanges(_repoPath, runner, () => Schedule(RepoChangeKind.None), checkLimit, _time);
        _workingWatcher = TryCreateWatcher(_repoPath);
        _gitWatcher = TryCreateWatcher(_gitDir);
        var resolvedCommonDir = _gitDir;
        if (!string.IsNullOrWhiteSpace(commonDir))
        {
            resolvedCommonDir = Path.GetFullPath(commonDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(resolvedCommonDir, _gitDir, StringComparison.OrdinalIgnoreCase))
            {
                _commonWatcher = TryCreateWatcher(resolvedCommonDir);
            }
        }

        _worktreesRoot = Path.Combine(resolvedCommonDir, "worktrees");
        _modulesRoot = Path.Combine(resolvedCommonDir, "modules");
        if (_workingWatcher is not null)
        {
            _workingWatcher.Changed += OnWorkingChanged;
            _workingWatcher.Created += OnWorkingChanged;
            _workingWatcher.Deleted += OnWorkingChanged;
            _workingWatcher.Renamed += OnWorkingRenamed;
            _workingWatcher.Error += OnWatcherError;
            _workingWatcher.EnableRaisingEvents = true;
        }

        if (_gitWatcher is not null)
        {
            _gitWatcher.Changed += OnGitChanged;
            _gitWatcher.Created += OnGitChanged;
            _gitWatcher.Deleted += OnGitChanged;
            _gitWatcher.Renamed += OnGitRenamed;
            _gitWatcher.Error += OnWatcherError;
            _gitWatcher.EnableRaisingEvents = true;
        }

        if (_commonWatcher is not null)
        {
            _commonWatcher.Changed += OnGitChanged;
            _commonWatcher.Created += OnGitChanged;
            _commonWatcher.Deleted += OnGitChanged;
            _commonWatcher.Renamed += OnGitRenamed;
            _commonWatcher.Error += OnWatcherError;
            _commonWatcher.EnableRaisingEvents = true;
        }
    }

    public event EventHandler<RepoChangeKind>? Changed;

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
        if (_workingWatcher is not null)
        {
            _workingWatcher.EnableRaisingEvents = false;
            _workingWatcher.Dispose();
        }

        if (_gitWatcher is not null)
        {
            _gitWatcher.EnableRaisingEvents = false;
            _gitWatcher.Dispose();
        }

        if (_commonWatcher is not null)
        {
            _commonWatcher.EnableRaisingEvents = false;
            _commonWatcher.Dispose();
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

    private void OnWorkingChanged(object sender, FileSystemEventArgs e) => HandleWorkingChange(e.FullPath, e.ChangeType);

    // Test seam (InternalsVisibleTo): tests deliver changes without a file system event.
    internal void HandleWorkingChange(string fullPath, WatcherChangeTypes change)
    {
        if (IsIgnoredWorkingPath(fullPath))
        {
            return;
        }

        if (IsGitmodulesPath(fullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Submodules);
        }
        else if (_workingChanges.Add(fullPath, change))
        {
            Schedule(RepoChangeKind.None);
        }
    }

    private void OnWorkingRenamed(object sender, RenamedEventArgs e)
    {
        if (IsIgnoredWorkingPath(e.FullPath) && IsIgnoredWorkingPath(e.OldFullPath))
        {
            return;
        }

        if (IsGitmodulesPath(e.FullPath) || IsGitmodulesPath(e.OldFullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Submodules);
            return;
        }

        var added = !IsIgnoredWorkingPath(e.FullPath) && _workingChanges.Add(e.FullPath, e.ChangeType);
        added |= !IsIgnoredWorkingPath(e.OldFullPath) && _workingChanges.Add(e.OldFullPath, e.ChangeType);
        if (added)
        {
            Schedule(RepoChangeKind.None);
        }
    }

    private bool IsGitmodulesPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        return string.Equals(
            normalized,
            Path.Combine(_repoPath, ".gitmodules"),
            StringComparison.OrdinalIgnoreCase);
    }

    private bool IsIgnoredWorkingPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        if (normalized.StartsWith(_gitDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, _gitDir, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized.StartsWith(Path.Combine(_repoPath, ".git") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, Path.Combine(_repoPath, ".git"), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.StartsWith(Path.Combine(_repoPath, ".worktrees") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void OnGitChanged(object sender, FileSystemEventArgs e) => HandleGitChange(e.FullPath, e.ChangeType);

    // Test seam (InternalsVisibleTo): tests deliver changes without a file system event.
    internal void HandleGitChange(string fullPath, WatcherChangeTypes change)
    {
        // A folder gets "Changed" when an entry in it changes, and the entry has its own event. Windows can report it
        // late, when the next git command opens the folder, also a command that only reads.
        if (IsIgnoredGitPath(fullPath) || (change == WatcherChangeTypes.Changed && Directory.Exists(fullPath)))
        {
            return;
        }

        if (IsWorktreesPath(fullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Worktrees);
        }
        else if (IsSubmoduleHeadPath(fullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Submodules);
        }
        else if (IsRefPath(fullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Refs);
        }
        else
        {
            Schedule(RepoChangeKind.Status);
        }
    }

    private void OnGitRenamed(object sender, RenamedEventArgs e)
    {
        if (IsIgnoredGitPath(e.FullPath))
        {
            return;
        }

        if (IsWorktreesPath(e.FullPath) || IsWorktreesPath(e.OldFullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Worktrees);
            return;
        }

        if (IsSubmoduleHeadPath(e.FullPath) || IsSubmoduleHeadPath(e.OldFullPath))
        {
            Schedule(RepoChangeKind.Status | RepoChangeKind.Submodules);
            return;
        }

        var isRef = IsRefPath(e.FullPath) || IsRefPath(e.OldFullPath);
        Schedule(isRef ? RepoChangeKind.Status | RepoChangeKind.Refs : RepoChangeKind.Status);
    }

    private bool IsSubmoduleHeadPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        if (!normalized.StartsWith(_modulesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(
            Path.GetFileName(normalized),
            "HEAD",
            StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWorktreesPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        return string.Equals(normalized, _worktreesRoot, StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith(_worktreesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIgnoredGitPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        if (normalized.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // With fsmonitor on, each "git status" writes a file here. An event for it starts the next status, with no end.
        if (normalized.Contains(Path.DirectorySeparatorChar + "fsmonitor--daemon", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // No view shows the snapshots, and an automatic one must not start a refresh.
        var separator = Path.DirectorySeparatorChar;
        if (normalized.Contains($"{separator}refs{separator}woodpile{separator}snapshots", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(normalized).StartsWith("woodpile-snapshot-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.Contains($"{separator}objects{separator}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRefPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        var name = Path.GetFileName(normalized);
        if (string.Equals(name, "HEAD", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "packed-refs", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var separator = Path.DirectorySeparatorChar;
        return normalized.Contains(separator + "refs" + separator, StringComparison.OrdinalIgnoreCase);
    }

    private void OnWatcherError(object sender, ErrorEventArgs e) => Schedule(RepoChangeKind.Status | RepoChangeKind.Refs);

    private void Schedule(RepoChangeKind kind)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _pending |= kind;
            // A git command of another program ends with a pause, so a change in the git folder waits for it.
            var delay = _pending == RepoChangeKind.None ? _pause.Next(_time) : EventPause.Milliseconds;
            _timer.Change(TimeSpan.FromMilliseconds(delay), Timeout.InfiniteTimeSpan);
        }
    }

    private async void OnTimer(object? state)
    {
        try
        {
            RepoChangeKind pending;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _pause.Reset();
                pending = _pending;
                _pending = RepoChangeKind.None;
            }

            // A change in the git folder never waits for the check. Its status shows the working tree changes too.
            if (pending != RepoChangeKind.None)
            {
                _workingChanges.Clear();
                Changed?.Invoke(this, pending);
            }
            else if (await _workingChanges.TakeVisibleAsync().ConfigureAwait(false) && !_disposed)
            {
                Changed?.Invoke(this, RepoChangeKind.Status);
            }
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void ReportError(Exception exception) => _log?.Error("app", $"Repository watcher: {exception}");
}
