using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public sealed partial class WorktreeListViewModel : ViewModelBase, IDisposable
{
    private readonly RepoSession _session;
    private readonly IUiDispatcher _ui;
    private readonly FileLog? _fileLog;
    private readonly SemaphoreSlim _worktreeStatusSlots;
    private readonly Func<RepoStatus?> _lastStatus;
    private readonly Func<bool> _ignoreDirtySubmodules;
    private readonly Func<RefreshMode> _refreshMode;
    private readonly Func<bool> _canRebuildSidebar;
    private readonly Func<Task> _rebuildSidebarAsync;
    private readonly Func<Func<CancellationToken, Task>, CancellationToken, Task<string?>> _executeAndRefresh;
    private readonly IUiTimer _activityTimer;
    private readonly Dictionary<string, WorktreeItem> _worktreeItemsByPath = new(PathComparer);
    private readonly Dictionary<string, WorktreeMonitor> _worktreeMonitors = new(PathComparer);
    private readonly Dictionary<string, BranchWorktree> _branchWorktrees = new(StringComparer.Ordinal);
    private readonly object _worktreeMetadataGate = new();
    private readonly Dictionary<string, Task<WorktreeMetadata>> _worktreeMetadataReads = new(PathComparer);
    private int _worktreesGeneration;
    private int _submodulesGeneration;
    private bool _disposed;

    public WorktreeListViewModel(
        RepoSession session,
        IUiDispatcher ui,
        FileLog? fileLog,
        SemaphoreSlim worktreeStatusSlots,
        Func<RepoStatus?> lastStatus,
        Func<bool> ignoreDirtySubmodules,
        Func<RefreshMode> refreshMode,
        Func<bool> canRebuildSidebar,
        Func<Task> rebuildSidebarAsync,
        Func<Func<CancellationToken, Task>, CancellationToken, Task<string?>> executeAndRefresh)
    {
        _session = session;
        _ui = ui;
        _fileLog = fileLog;
        _worktreeStatusSlots = worktreeStatusSlots;
        _lastStatus = lastStatus;
        _ignoreDirtySubmodules = ignoreDirtySubmodules;
        _refreshMode = refreshMode;
        _canRebuildSidebar = canRebuildSidebar;
        _rebuildSidebarAsync = rebuildSidebarAsync;
        _executeAndRefresh = executeAndRefresh;
        _activityTimer = ui.CreateTimer(TimeSpan.FromSeconds(30), UpdateAllWorktreeActivityDisplay);
        _activityTimer.Start();
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private string RepoPath => _session.RepoPath;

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

    [ObservableProperty]
    private bool _hasSubmoduleChanges;

    public int WorktreeActiveThresholdMinutes { get; set; } = Settings.WorktreeSettings.DefaultActiveThresholdMinutes;

    public BranchWorktree? WorktreeOf(string branchName) => _branchWorktrees.GetValueOrDefault(branchName);

    public Dictionary<string, BranchWorktree> CaptureBranchWorktrees() => new(_branchWorktrees, StringComparer.Ordinal);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _worktreesGeneration++;
        _submodulesGeneration++;
        _activityTimer.Stop();
        foreach (var monitor in _worktreeMonitors.Values)
        {
            monitor.Dispose();
        }

        _worktreeMonitors.Clear();
    }

    private sealed class WorktreeMonitor : IDisposable
    {
        private readonly CancellationTokenSource _lifetime = new();

        public WorktreeMonitor(string path, WorktreeWatcher watcher)
        {
            Path = path;
            Watcher = watcher;
            Token = _lifetime.Token;
        }

        /// <summary>Canceled when the list drops the monitor. Its reads must not change a row after that.</summary>
        public CancellationToken Token { get; }

        public string Path { get; }

        public WorktreeWatcher Watcher { get; }

        public DateTime LastStatusUtc { get; set; } = DateTime.MinValue;

        public int? LastChangesCount { get; set; }

        public DateTimeOffset? LastActivity { get; set; }

        public StatusPace StatusPace { get; } = new();

        private CancellationTokenSource? _delayCancellation;

        public void SetDelayCancellation(CancellationTokenSource cancellation)
        {
            CancellationSources.CancelAndDispose(ref _delayCancellation);
            _delayCancellation = cancellation;
        }

        public void Dispose()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            CancellationSources.CancelAndDispose(ref _delayCancellation);
            Watcher.Dispose();
        }
    }

    private sealed record WorktreeReadResult(
        WorktreeInfo Worktree,
        string Path,
        bool IsCurrent,
        bool PathExists,
        int ChangesCount,
        bool StatusRead,
        DateTimeOffset? Activity,
        bool ActivityRead,
        WorktreeMetadata Metadata);
}
