using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public ObservableCollection<WorktreeItem> Worktrees { get; } = [];

    [ObservableProperty]
    private ObservableCollection<SubmoduleItem> _submodules = [];

    [ObservableProperty]
    private string _worktreesHeader = "WORKTREES";

    [ObservableProperty]
    private int _worktreesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveWorktrees))]
    private int _activeWorktreesCount;

    public bool HasActiveWorktrees => ActiveWorktreesCount > 0;

    [ObservableProperty]
    private bool _hasPrunableWorktrees;

    [ObservableProperty]
    private string _submodulesHeader = "SUBMODULES";

    [ObservableProperty]
    private int _submodulesCount;

    private async Task<IReadOnlyList<WorktreeInfo>> TryReadWorktreesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadWorktreesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return [];
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> ReadWorktreeAgentMapAsync(
        IReadOnlyList<WorktreeInfo> worktrees,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(PathComparer);
        var operations = new WorktreeOps(Session.Runner);
        foreach (var worktree in worktrees)
        {
            if (PathsEqual(worktree.Path, RepoPath) || !Directory.Exists(worktree.Path))
            {
                continue;
            }

            var metadata = await ReadWorktreeMetadataSharedAsync(operations, worktree.Path, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(metadata.Agent))
            {
                result[NormalizePath(worktree.Path)] = metadata.Agent.Trim();
            }
        }

        return result;
    }

    private async Task<WorktreeMetadata> ReadWorktreeMetadataSharedAsync(
        WorktreeOps operations,
        string path,
        CancellationToken cancellationToken)
    {
        var key = NormalizePath(path);
        Task<WorktreeMetadata> task;
        lock (_worktreeMetadataGate)
        {
            if (!_worktreeMetadataReads.TryGetValue(key, out task!) || task.IsCompleted)
            {
                task = operations.ReadMetadataAsync(path, CancellationToken.None);
                _worktreeMetadataReads[key] = task;
            }
        }

        try
        {
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        // Broken labels must not break the worktree list. "Edit labels..." shows the error.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or GitException or ArgumentException or NotSupportedException)
        {
            return new WorktreeMetadata();
        }
        finally
        {
            lock (_worktreeMetadataGate)
            {
                if (_worktreeMetadataReads.TryGetValue(key, out var current) && ReferenceEquals(current, task))
                {
                    _worktreeMetadataReads.Remove(key);
                }
            }
        }
    }

    private async Task UpdateWorktreeItemsAsync(
        IReadOnlyList<WorktreeInfo> worktrees,
        RepoStatus currentStatus,
        int generation,
        CancellationToken cancellationToken)
    {
        if (generation != _worktreesGeneration)
        {
            return;
        }

        var linkedWorktrees = worktrees.Where(worktree => !worktree.IsMain).ToList();
        var desiredPaths = linkedWorktrees.Select(worktree => NormalizePath(worktree.Path)).ToHashSet(PathComparer);
        foreach (var path in _worktreeMonitors.Keys.Where(path => !desiredPaths.Contains(path)).ToList())
        {
            _worktreeMonitors[path].Dispose();
            _worktreeMonitors.Remove(path);
        }

        foreach (var path in _worktreeItemsByPath.Keys.Where(path => !desiredPaths.Contains(path)).ToList())
        {
            _worktreeItemsByPath.Remove(path);
        }

        var desiredItems = new List<WorktreeItem>(linkedWorktrees.Count);
        var operations = new WorktreeOps(Session.Runner);
        // Not the slots of all tabs: a command of the user must not wait for their background statuses.
        using var semaphore = new SemaphoreSlim(4, 4);
        var tasks = new List<Task<WorktreeReadResult>>(linkedWorktrees.Count);
        foreach (var worktree in linkedWorktrees)
        {
            var path = NormalizePath(worktree.Path);
            var isCurrent = PathsEqual(path, RepoPath);
            var pathExists = Directory.Exists(path);
            var monitor = pathExists ? GetOrCreateWorktreeMonitor(path) : null;
            var cachedCount = monitor?.LastChangesCount;
            var cachedAt = monitor?.LastStatusUtc ?? default;
            var hasActivity = monitor?.LastActivity is not null;
            tasks.Add(ReadWorktreeDataAsync(worktree, path, isCurrent, pathExists, cachedCount, cachedAt, hasActivity));
        }

        var results = await Task.WhenAll(tasks);
        if (generation != _worktreesGeneration)
        {
            return;
        }

        foreach (var result in results)
        {
            _worktreeMonitors.TryGetValue(result.Path, out var monitor);
            if (monitor is not null)
            {
                if (result.IsCurrent || result.StatusRead)
                {
                    monitor.LastChangesCount = result.ChangesCount;
                    monitor.LastStatusUtc = DateTime.UtcNow;
                }

                if (result.ActivityRead && result.Activity is not null)
                {
                    monitor.LastActivity = result.Activity;
                }
            }

            if (!_worktreeItemsByPath.TryGetValue(result.Path, out var item))
            {
                item = new WorktreeItem(result.Path, isMain: false, FolderName(result.Path));
                _worktreeItemsByPath[result.Path] = item;
            }

            item.IsCurrent = result.IsCurrent;
            item.Name = FolderName(result.Path);
            item.BranchName = result.Worktree.Branch ?? string.Empty;
            item.BranchText = FormatWorktreeBranch(result.Worktree);
            item.IsLocked = result.Worktree.IsLocked;
            item.IsPrunable = result.Worktree.IsPrunable;
            item.ChangesCount = result.ChangesCount;
            item.ChangesText = result.PathExists ? FormatChangesCount(result.ChangesCount) : "—";
            item.Agent = result.Metadata.Agent.Trim();
            item.Task = result.Metadata.Task.Trim();
            item.Status = result.Metadata.Status.Trim();
            desiredItems.Add(item);
        }

        async Task<WorktreeReadResult> ReadWorktreeDataAsync(
            WorktreeInfo worktree,
            string path,
            bool isCurrent,
            bool pathExists,
            int? cachedCount,
            DateTime cachedAt,
            bool hasActivity)
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var effectiveStatus = isCurrent ? _lastStatus ?? currentStatus : currentStatus;
                var changesCount = pathExists ? CountChangedFiles(effectiveStatus.Changes) : 0;
                IReadOnlyList<FileChange> changes = pathExists ? effectiveStatus.Changes : [];
                var statusRead = false;
                if (!isCurrent && pathExists)
                {
                    if (cachedCount is { } cached
                        && DateTime.UtcNow - cachedAt < TimeSpan.FromSeconds(5))
                    {
                        changesCount = cached;
                        changes = [];
                    }
                    else
                    {
                        try
                        {
                            var status = await operations.ReadStatusAsync(path, cancellationToken).ConfigureAwait(false);
                            changesCount = CountChangedFiles(status.Changes);
                            changes = status.Changes;
                            statusRead = true;
                        }
                        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
                        {
                            changesCount = cachedCount ?? 0;
                            changes = [];
                        }
                    }
                }
                else if (isCurrent && pathExists)
                {
                    statusRead = true;
                }

                DateTimeOffset? activity = null;
                var activityRead = false;
                if (pathExists && !hasActivity)
                {
                    try
                    {
                        activity = await operations.GetInitialActivityAsync(path, changes, cancellationToken).ConfigureAwait(false);
                        activityRead = true;
                    }
                    catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
                    {
                    }
                }

                var metadata = new WorktreeMetadata();
                if (pathExists)
                {
                    metadata = await ReadWorktreeMetadataSharedAsync(operations, path, cancellationToken).ConfigureAwait(false);
                }

                return new WorktreeReadResult(
                    worktree,
                    path,
                    isCurrent,
                    pathExists,
                    changesCount,
                    statusRead,
                    activity,
                    activityRead,
                    metadata);
            }
            finally
            {
                semaphore.Release();
            }
        }

        if (generation != _worktreesGeneration)
        {
            return;
        }

        for (var i = Worktrees.Count - 1; i >= 0; i--)
        {
            if (!desiredItems.Contains(Worktrees[i]))
            {
                Worktrees.RemoveAt(i);
            }
        }

        for (var i = 0; i < desiredItems.Count; i++)
        {
            var item = desiredItems[i];
            if (i < Worktrees.Count && ReferenceEquals(Worktrees[i], item))
            {
                continue;
            }

            var existingIndex = -1;
            for (var j = i; j < Worktrees.Count; j++)
            {
                if (ReferenceEquals(Worktrees[j], item))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                Worktrees.Move(existingIndex, i);
            }
            else
            {
                Worktrees.Insert(i, item);
            }
        }

        WorktreesHeader = $"WORKTREES ({Worktrees.Count})";
        WorktreesCount = Worktrees.Count;
        HasPrunableWorktrees = Worktrees.Any(item => item.IsPrunable);
        UpdateAllWorktreeActivityDisplay();
    }

    public void StopWorktreeMonitor(string path)
    {
        var normalized = NormalizePath(path);
        if (_worktreeMonitors.Remove(normalized, out var monitor))
        {
            monitor.Dispose();
        }

        if (_worktreeItemsByPath.Remove(normalized, out var item))
        {
            Worktrees.Remove(item);
        }

        WorktreesHeader = $"WORKTREES ({Worktrees.Count})";
        WorktreesCount = Worktrees.Count;
        HasPrunableWorktrees = Worktrees.Any(item => item.IsPrunable);
        UpdateAllWorktreeActivityDisplay();
    }

    private void UpdateAllWorktreeActivityDisplay()
    {
        foreach (var item in Worktrees)
        {
            _worktreeMonitors.TryGetValue(NormalizePath(item.Path), out var monitor);
            UpdateWorktreeActivityDisplay(item, monitor);
        }

        ActiveWorktreesCount = Worktrees.Count(item => !item.IsMain && item.IsActive);
    }

    private void UpdateWorktreeActivityDisplay(WorktreeItem item, WorktreeMonitor? monitor)
    {
        var status = item.Status.Trim();
        var lastActivity = monitor?.LastActivity;
        if (lastActivity is null)
        {
            item.IsActive = false;
            item.ActivityText = status;
            return;
        }

        var age = DateTimeOffset.UtcNow - lastActivity.Value;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        var threshold = TimeSpan.FromMinutes(Math.Max(1, WorktreeActiveThresholdMinutes));
        var isActive = age < threshold;
        item.IsActive = isActive;
        var ageText = isActive ? FormatActiveAge(age) : FormatIdleAge(age);
        var text = $"{(isActive ? "active" : "idle")} · {ageText}";
        if (status.Length > 0)
        {
            text += $" · {status}";
        }

        item.ActivityText = text;
    }

    private static string FormatActiveAge(TimeSpan age)
    {
        if (age.TotalMinutes < 1)
        {
            return "<1 min ago";
        }

        if (age.TotalMinutes < 60)
        {
            return $"{(int)age.TotalMinutes} min ago";
        }

        return $"{(int)age.TotalHours} h ago";
    }

    private static string FormatIdleAge(TimeSpan age)
    {
        if (age.TotalHours < 1)
        {
            return $"{(int)age.TotalMinutes} min";
        }

        return $"{(int)age.TotalHours} h";
    }

    private WorktreeMonitor GetOrCreateWorktreeMonitor(string path)
    {
        if (_worktreeMonitors.TryGetValue(path, out var existing))
        {
            return existing;
        }

        var watcher = new WorktreeWatcher(path, Session.Runner);
        watcher.Activity += (_, _) => OnWorktreeActivity(path);
        var monitor = new WorktreeMonitor(path, watcher);
        _worktreeMonitors[path] = monitor;
        return monitor;
    }

    private void OnWorktreeActivity(string path)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_worktreeMonitors.TryGetValue(path, out var monitor))
            {
                return;
            }

            monitor.LastActivity = DateTimeOffset.UtcNow;
            if (_worktreeItemsByPath.TryGetValue(path, out var item))
            {
                UpdateWorktreeActivityDisplay(item, monitor);
            }

            QueueWorktreeStatusRefresh(path);
        });
    }

    private void QueueWorktreeStatusRefresh(string path)
    {
        // The status of the tab covers its own folder.
        if (PathsEqual(path, RepoPath) || !_worktreeMonitors.TryGetValue(path, out var monitor))
        {
            return;
        }

        StartWorktreeStatusWait(monitor, monitor.StatusPace.Request(DateTime.UtcNow - monitor.LastStatusUtc, _isInBackground));
    }

    private void ResumeWorktreeStatus()
    {
        foreach (var monitor in _worktreeMonitors.Values)
        {
            StartWorktreeStatusWait(monitor, monitor.StatusPace.Resume());
        }
    }

    private void StartWorktreeStatusWait(WorktreeMonitor monitor, TimeSpan? delay)
    {
        if (delay is not { } wait)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        var delayToken = cancellation.Token;
        monitor.SetDelayCancellation(cancellation);
        App.FireAndForget(
            Task.Run(async () =>
            {
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, delayToken).ConfigureAwait(false);
                }

                await _worktreeStatusSlots.WaitAsync(delayToken).ConfigureAwait(false);
                try
                {
                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        if (!delayToken.IsCancellationRequested && monitor.StatusPace.Start(_isInBackground))
                        {
                            await RefreshWorktreeStatusAsync(monitor);
                        }
                    });
                }
                finally
                {
                    _worktreeStatusSlots.Release();
                }
            }),
            "Worktree status refresh");
    }

    private async Task RefreshWorktreeStatusAsync(WorktreeMonitor monitor)
    {
        var path = monitor.Path;
        var watch = Stopwatch.StartNew();
        try
        {
            var operations = new WorktreeOps(Session.Runner);
            var status = await operations.ReadStatusAsync(path);
            watch.Stop();
            var changedFileCount = CountChangedFiles(status.Changes);
            monitor.LastChangesCount = changedFileCount;
            monitor.LastStatusUtc = DateTime.UtcNow;
            if (monitor.LastActivity is null)
            {
                monitor.LastActivity = await operations.GetInitialActivityAsync(path, status.Changes);
            }

            if (_worktreeItemsByPath.TryGetValue(path, out var item))
            {
                item.ChangesCount = changedFileCount;
                item.ChangesText = FormatChangesCount(changedFileCount);
                UpdateWorktreeActivityDisplay(item, monitor);
            }
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            var next = monitor.StatusPace.Finish(watch.Elapsed, _isInBackground);
            if (_worktreeMonitors.TryGetValue(path, out var current) && ReferenceEquals(current, monitor))
            {
                StartWorktreeStatusWait(monitor, next);
            }
        }
    }

    private bool UpdateBranchWorktreeMap(IReadOnlyList<WorktreeInfo> worktrees)
    {
        var previous = new Dictionary<string, string>(_branchWorktrees, StringComparer.Ordinal);
        _branchWorktrees.Clear();
        foreach (var worktree in worktrees)
        {
            if (!worktree.IsMain
                && !string.IsNullOrEmpty(worktree.Branch)
                && !PathsEqual(worktree.Path, RepoPath))
            {
                _branchWorktrees[worktree.Branch] = worktree.Path;
            }
        }

        if (previous.Count != _branchWorktrees.Count)
        {
            return true;
        }

        foreach (var (branch, path) in previous)
        {
            if (!_branchWorktrees.TryGetValue(branch, out var current) || !string.Equals(current, path, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatWorktreeBranch(WorktreeInfo worktree)
    {
        var branch = string.IsNullOrEmpty(worktree.Branch) ? "detached HEAD" : worktree.Branch;
        if (worktree.IsLocked)
        {
            branch += " · locked";
        }

        if (worktree.IsPrunable)
        {
            branch += " · missing";
        }

        return branch;
    }

    public Task<string?> UpdateSubmodulesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new SubmoduleOps(Session.Runner).UpdateAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> SetWorktreeLockedAsync(string path, bool locked, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => locked
                ? new WorktreeOps(Session.Runner).LockAsync(RepoPath, path, onOutput, cancellationToken: token)
                : new WorktreeOps(Session.Runner).UnlockAsync(RepoPath, path, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> PruneWorktreesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new WorktreeOps(Session.Runner).PruneAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);
}
