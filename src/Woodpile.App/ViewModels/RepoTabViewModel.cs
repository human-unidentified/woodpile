using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Shell;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase, IDisposable, IRepoBrowserHost
{
    private const int BatchSize = 500;
    private const int EligibilityDebounceMs = 300;
    private const int QuietCommandWaitMs = 1000;
    private const long HealthSuggestionThresholdMs = 500;
    private const int MultiFileMaxFiles = 50;
    private const int MultiFileMaxLines = 20000;

    private readonly DispatcherTimer _activityTimer;
    private readonly DispatcherTimer _autoFetchTimer;
    private readonly DispatcherTimer _sidebarFilterTimer;
    private int _autoFetchMinutes;
    private CancellationTokenSource? _historyCancellation;
    private CancellationTokenSource? _detailsCancellation;
    private CancellationTokenSource? _eligibilityCancellation;
    private CancellationTokenSource? _fileDiffCancellation;
    private CancellationTokenSource? _fileHistoryCancellation;
    private CancellationTokenSource? _fileHistoryDiffCancellation;
    private string _fileHistoryPath = string.Empty;
    private string? _selectedSha;
    private HistoryItemsSource? _historySource;
    private SearchResultsSource? _activeSearchSource;
    private CancellationTokenSource? _searchCancellation;
    private int _searchGeneration;
    private HistoryRow? _selectedBeforeSearch;
    private bool _hadSelectionBeforeSearch;
    private readonly PathIndexBuildCoordinator _pathIndexCoordinator;
    private PathIndex? _pathIndex;
    private TaskCompletionSource<PathIndex?> _pathIndexReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _pathIndexCancellation;
    private Task? _pathIndexTask;
    private bool _pathIndexBuildRequested;
    private bool _pathIndexDisposed;
    private readonly List<BranchItem> _allBranches = [];    private readonly List<(string Name, string Sha)> _allRemoteRefs = [];
    private readonly List<(string Name, string Sha)> _allTags = [];
    private readonly HashSet<string> _collapsedWhileFiltering = new(StringComparer.Ordinal);
    private string _collapsedFilter = string.Empty;
    private string _appliedFilter = string.Empty;
    private SidebarFolderState? _folderState;
    private int _sidebarGeneration;
    private bool _sidebarBuildPending;
    private string? _lastCurrentBranch;

    [ObservableProperty]
    private string _sidebarFilter = string.Empty;

    private RepoState _repoState = RepoState.Clean;
    private readonly RepoWatcher _watcher;
    private readonly Dictionary<string, WorktreeItem> _worktreeItemsByPath = new(PathComparer);
    private readonly Dictionary<string, WorktreeMonitor> _worktreeMonitors = new(PathComparer);
    private readonly Dictionary<string, string> _branchWorktrees = new(StringComparer.Ordinal);
    private readonly IPlatformShell _platformShell;
    private readonly AutoFetchCoordinator _autoFetchCoordinator;
    private readonly PendingCommands _pendingCommands = new();
    private readonly object _changeGate = new();
    private RepoChangeKind _pendingChange;
    private bool _refreshQueued;
    private bool _bulkInfoRefresh;
    private readonly object _worktreeMetadataGate = new();
    private readonly Dictionary<string, Task<WorktreeMetadata>> _worktreeMetadataReads = new(PathComparer);
    private bool _healthChecked;
    private bool _disposed;
    private int _statusGeneration;
    private int _refsGeneration;
    private int _worktreesGeneration;
    private int _submodulesGeneration;
    private RepoStatus? _lastStatus;
    private string? _lastRefsOutput;
    private IReadOnlyList<RefInfo> _lastRefs = [];
    private bool _refsLoaded;

    public RepoTabViewModel(
        RepoSession session,
        IPlatformShell platformShell,
        PathIndexBuildCoordinator pathIndexCoordinator,
        AutoFetchCoordinator autoFetchCoordinator)
    {
        Session = session;
        _platformShell = platformShell;
        _pathIndexCoordinator = pathIndexCoordinator;
        _autoFetchCoordinator = autoFetchCoordinator;
        Progress = new TabProgress();
        var trimmed = session.RepoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        var folderName = string.IsNullOrEmpty(name) ? session.RepoPath : name;
        IsWorktree = !PathsEqual(session.GitDir, session.CommonDir);
        if (IsWorktree)
        {
            var commonTrimmed = session.CommonDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var mainFolder = Path.GetFileName(Path.GetDirectoryName(commonTrimmed));
            _mainFolderName = string.IsNullOrEmpty(mainFolder) ? commonTrimmed : mainFolder;
            WorktreeName = folderName;
        }
        else
        {
            _mainFolderName = folderName;
        }

        SetDisplayName(string.Empty);
        Blame = new BlameViewModel(session, ShowCommitFromBlame);
        Blame.CloseRequested += (_, _) => CloseBlame();

        _watcher = new RepoWatcher(session.RepoPath, session.GitDir, session.CommonDir, session.Runner);
        _watcher.Changed += OnRepositoryChanged;
        _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _activityTimer.Tick += (_, _) => UpdateAllWorktreeActivityDisplay();
        _activityTimer.Start();
        _autoFetchTimer = new DispatcherTimer();
        _autoFetchTimer.Tick += (_, _) => App.FireAndForget(AutoFetchAsync(), "Auto fetch");
        _draftTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _draftTimer.Tick += (_, _) =>
        {
            _draftTimer.Stop();
            RaiseCommitDraft();
        };
        _sidebarFilterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _sidebarFilterTimer.Tick += (_, _) =>
        {
            _sidebarFilterTimer.Stop();
            App.FireAndForget(RebuildSidebarAsync(), "Filter sidebar");
        };
    }

    public void SetAutoFetchMinutes(int minutes)
    {
        _autoFetchMinutes = Math.Clamp(minutes, 0, 1440);
        _autoFetchTimer.Stop();
        if (_autoFetchMinutes > 0)
        {
            _autoFetchTimer.Interval = TimeSpan.FromMinutes(_autoFetchMinutes);
            _autoFetchTimer.Start();
        }
    }

    private async Task AutoFetchAsync()
    {
        if (_disposed || _autoFetchMinutes <= 0 || Progress.IsRunning)
        {
            return;
        }

        var commonDir = Session.CommonDir;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        if (!_autoFetchCoordinator.TryBegin(commonDir, cancellation))
        {
            return;
        }

        try
        {
            // A false result means the queue is busy. The next tick tries again.
            await Session.TryRunMutatingAsync(
                token => new RemoteOps(Session.Runner).FetchAsync(
                    RepoPath,
                    additionalEnvironment: new Dictionary<string, string> { ["GCM_INTERACTIVE"] = "never" },
                    cancellationToken: token),
                cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            _autoFetchCoordinator.End(commonDir);
        }
    }

    private void OnRepositoryChanged(object? sender, RepoChangeKind kind)
    {
        lock (_changeGate)
        {
            _pendingChange |= kind;
            if (_refreshQueued)
            {
                return;
            }

            _refreshQueued = true;
        }

        Dispatcher.UIThread.Post(async () => await RunQueuedRefreshesAsync());
    }

    private async Task RunQueuedRefreshesAsync()
    {
        try
        {
            while (!_disposed)
            {
                RepoChangeKind kind;
                lock (_changeGate)
                {
                    if (_pendingChange == RepoChangeKind.None)
                    {
                        return;
                    }

                    kind = _pendingChange;
                    _pendingChange = RepoChangeKind.None;
                }

                try
                {
                    await RefreshForChangeAsync(kind);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception exception) when (RefreshParts.IsReadError(exception))
                {
                    (Avalonia.Application.Current as App)?.LogCritical("Repository watcher refresh", exception);
                }
            }
        }
        finally
        {
            bool reschedule;
            lock (_changeGate)
            {
                reschedule = !_disposed && _pendingChange != RepoChangeKind.None;
                if (!reschedule)
                {
                    _refreshQueued = false;
                }
            }

            if (reschedule)
            {
                Dispatcher.UIThread.Post(async () => await RunQueuedRefreshesAsync());
            }
        }
    }

    public event Action? RefsChanged;

    public event Action? Closed;

    public IEnumerable<string> LocalBranchNames => _allBranches.Select(branch => branch.Name);

    public string BrowserReference => _lastStatus?.Branch is { Length: > 0 } branch ? branch : "HEAD";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Closed?.Invoke();
        Closed = null;
        RefsChanged = null;
        RefreshFailed = null;
        _disposed = true;
        _statusGeneration++;
        _refsGeneration++;
        _worktreesGeneration++;
        _submodulesGeneration++;
        _activityTimer.Stop();
        _autoFetchTimer.Stop();
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _historyLabelsCancellation);
        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _staleDetailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);
        Blame.Dispose();
        CancelAndDispose(ref _changesDiffCancellation);
        CancelAndDispose(ref _searchCancellation);
        CancelAndDispose(ref _pathIndexCancellation);
        CancelAndDispose(ref _eligibilityCancellation);
        _sidebarFilterTimer.Stop();
        _draftTimer.Stop();
        _searchGeneration++;
        _pathIndexDisposed = true;
        _pathIndexBuildRequested = false;
        _watcher.Dispose();
        foreach (var monitor in _worktreeMonitors.Values)
        {
            monitor.Dispose();
        }

        _worktreeMonitors.Clear();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cancellation)
    {
        var current = cancellation;
        cancellation = null;
        if (current is null)
        {
            return;
        }

        try
        {
            current.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            current.Dispose();
        }
    }

    public int WorktreeActiveThresholdMinutes { get; set; } = 10;

    public string BaseBranch { get; set; } = string.Empty;

    public bool IgnoreDirtySubmodules { get; set; }

    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static bool PathsEqual(string first, string second) => string.Equals(
        NormalizePath(first),
        NormalizePath(second),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public RepoSession Session { get; }

    public TabProgress Progress { get; }

    private readonly string _mainFolderName;

    [ObservableProperty]
    private string _title = string.Empty;

    public void SetDisplayName(string? displayName)
    {
        var custom = string.IsNullOrWhiteSpace(displayName) ? string.Empty : displayName.Trim();
        var mainName = custom.Length > 0 ? custom : _mainFolderName;
        Title = IsWorktree ? $"{mainName} \u00B7 {WorktreeName}" : mainName;
    }

    public bool IsWorktree { get; }

    public string WorktreeName { get; } = string.Empty;

    public string RepoPath => Session.RepoPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllBranches))]
    [NotifyPropertyChangedFor(nameof(IsCurrentBranchScope))]
    private bool _showAllBranches;

    public bool IsAllBranches => ShowAllBranches;

    public bool IsCurrentBranchScope => !ShowAllBranches;

    public Task SetHistoryScopeAsync(bool showAllBranches)
    {
        ShowAllBranches = showAllBranches;
        return LoadHistoryAsync();
    }

    /// <summary>A write command waits or runs. Auto-fetch and reads do not count.</summary>
    public bool IsBusy => Progress.IsRunning || _pendingCommands.IsBusy;

    public async Task WhenIdleAsync()
    {
        while (IsBusy)
        {
            await Task.WhenAll(Progress.WhenIdleAsync(), _pendingCommands.WhenIdleAsync());
        }
    }

    /// <summary>Gives a command without a progress sheet a moment to end, so a close does not ask for nothing.</summary>
    /// <returns>False when the tab is still busy.</returns>
    public async Task<bool> WaitForQuietCommandAsync()
    {
        if (!Progress.IsRunning)
        {
            await Task.WhenAny(WhenIdleAsync(), Task.Delay(QuietCommandWaitMs));
        }

        return !IsBusy;
    }

    public Task RunMutatingAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) =>
        RunMutatingAsync(action, refresh: null, cancellationToken);

    /// <param name="refresh">Runs in the same queue slot, but a close does not wait for it.</param>
    private async Task RunMutatingAsync(Func<CancellationToken, Task> action, Func<Task>? refresh, CancellationToken cancellationToken)
    {
        using var pending = _pendingCommands.Begin();
        _autoFetchCoordinator.CancelRunning(Session.CommonDir);
        var tracked = Progress.IsRunning && cancellationToken == Progress.Cancellation.Token;
        if (tracked)
        {
            Progress.IsQueued = true;
        }

        var started = false;
        try
        {
            await Session.RunMutatingAsync(
                token => Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    started = true;
                    _runningCommands++;
                    if (tracked)
                    {
                        Progress.IsQueued = false;
                    }

                    await action(token);
                    if (refresh is not null)
                    {
                        pending.Dispose();
                        await refresh();
                    }
                }),
                cancellationToken);
        }
        finally
        {
            if (tracked)
            {
                Progress.IsQueued = false;
            }

            if (started && --_runningCommands == 0 && _historyCheckDeferred)
            {
                _historyCheckDeferred = false;
                // The caller continues first, and it can start the load itself.
                Dispatcher.UIThread.Post(ReloadHistoryIfOutdated, DispatcherPriority.Background);
            }
        }
    }

    private async Task<string?> ExecuteAndRefreshAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await RunMutatingAsync(async token =>
            {
                try
                {
                    await action(token);
                }
                catch
                {
                    // A command that failed or stopped can still change the repository.
                    await RefreshAfterCommandAsync();
                    ReloadHistoryIfOutdated();
                    throw;
                }

                await RefreshAfterCommandAsync();
            }, cancellationToken);
            if (_disposed)
            {
                return null;
            }

            App.FireAndForget(LoadHistoryAsync(), "Load history");
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            return error.Length > 0 ? error : exception.Message;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }
}
