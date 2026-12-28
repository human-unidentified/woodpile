using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase, IDisposable, IRepoBrowserHost
{
    private const int BatchSize = 500;
    private const int EligibilityDebounceMs = 300;
    private const long HealthSuggestionThresholdMs = 500;
    private const int MultiFileMaxFiles = 50;
    private const int MultiFileMaxLines = 20000;

    private readonly IUiTimer _activityTimer;
    private readonly IUiTimer _autoFetchTimer;
    private readonly IUiTimer _sidebarFilterTimer;
    private int _autoFetchMinutes;
    private CancellationTokenSource? _historyCancellation;
    private CancellationTokenSource? _detailsCancellation;
    private CancellationTokenSource? _eligibilityCancellation;
    private CancellationTokenSource? _amendCancellation;
    private CancellationTokenSource? _fileDiffCancellation;
    private string? _selectedSha;
    private HistoryItemsSource? _historySource;
    private SearchResultsSource? _activeSearchSource;
    private CancellationTokenSource? _searchCancellation;
    private int _searchGeneration;
    private string? _selectedBeforeSearch;
    private string? _selectedInSearch;
    private HistoryPlace? _placeBeforeSearch;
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
    private bool _initialSidebarRowsShown;
    private string? _lastCurrentBranch;

    [ObservableProperty]
    private string _sidebarFilter = string.Empty;

    private readonly RepoWatcher _watcher;
    private readonly Dictionary<string, WorktreeItem> _worktreeItemsByPath = new(PathComparer);
    private readonly Dictionary<string, WorktreeMonitor> _worktreeMonitors = new(PathComparer);
    private readonly Dictionary<string, string> _branchWorktrees = new(StringComparer.Ordinal);
    private readonly IPlatformShell _platformShell;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService _syntax;
    private readonly FileLog? _fileLog;
    private readonly string _cacheDirectory;
    private readonly AutoFetchCoordinator _autoFetchCoordinator;
    private readonly SemaphoreSlim _worktreeStatusSlots;
    private readonly PendingCommands _pendingCommands = new();
    private readonly RefreshQueue _refreshQueue = new();
    private RefreshMode _refreshMode;
    private bool _bulkInfoRefresh;
    private readonly object _worktreeMetadataGate = new();
    private readonly Dictionary<string, Task<WorktreeMetadata>> _worktreeMetadataReads = new(PathComparer);
    private readonly CancellationTokenSource _lifetime = new();
    private bool _healthChecked;
    private bool _disposed;
    private int _statusGeneration;
    private int _shownStatusGeneration;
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
        IUiDispatcher ui,
        FileLog? fileLog,
        string cacheDirectory,
        PathIndexBuildCoordinator pathIndexCoordinator,
        AutoFetchCoordinator autoFetchCoordinator,
        SemaphoreSlim worktreeStatusSlots,
        SyntaxService syntax)
    {
        Session = session;
        _syntax = syntax;
        _platformShell = platformShell;
        _ui = ui;
        _fileLog = fileLog;
        _cacheDirectory = cacheDirectory;
        _pathIndexCoordinator = pathIndexCoordinator;
        _autoFetchCoordinator = autoFetchCoordinator;
        _worktreeStatusSlots = worktreeStatusSlots;
        Progress = new TabProgress(ui);
        DialogCommands = new DialogCommandGate(busy => Progress.IsPreparingDialog = busy);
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
        Blame = new BlameViewModel(session, ui, syntax, ShowCommitFromBlame);
        Blame.CloseRequested += (_, _) => CloseBlame();
        FileHistory = new FileHistoryViewModel(session, ui, syntax, fileLog, () => IsBlameView);
        FileHistory.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.IsOpen))
            {
                OnPropertyChanged(nameof(IsFileHistoryView));
            }
        };

        _watcher = new RepoWatcher(session.RepoPath, session.GitDir, session.CommonDir, session.Runner);
        _watcher.Changed += OnRepositoryChanged;
        _activityTimer = ui.CreateTimer(TimeSpan.FromSeconds(30), UpdateAllWorktreeActivityDisplay);
        _activityTimer.Start();
        _autoFetchTimer = ui.CreateTimer(TimeSpan.Zero, () => _ui.Observe(AutoFetchAsync(), "Auto fetch"));
        Drafts = new CommitDraftKeeper(
            ui,
            () => _autoFilledMessage,
            text => _headMessage is { } head && CommitMessageRules.IsUnchanged(head, text));
        _sidebarFilterTimer = ui.CreateTimer(TimeSpan.FromMilliseconds(150), () =>
        {
            _sidebarFilterTimer!.Stop();
            _ui.Observe(RebuildSidebarAsync(), "Filter sidebar");
        });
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
        else
        {
            AutoFetchState.Clear();
        }
    }

    public AutoFetchState AutoFetchState => _autoFetchCoordinator.StateOf(Session.CommonDir);

    private Task AutoFetchAsync() =>
        _disposed || _autoFetchMinutes <= 0 || Progress.IsRunning
            ? Task.CompletedTask
            : AutoFetch.RunAsync(Session, _autoFetchCoordinator);

    internal void OnRepositoryChanged(object? sender, RepoChangeKind kind)
    {
        if (_refreshQueue.Add(kind))
        {
            StartQueuedRefreshes();
        }
    }

    /// <summary>A faster mode shows the waiting changes at once.</summary>
    public void SetRefreshMode(RefreshMode mode)
    {
        var isFaster = mode < _refreshMode;
        _refreshMode = mode;
        if (_refreshQueue.SetMode(mode))
        {
            StartQueuedRefreshes();
        }

        if (isFaster)
        {
            ResumeWorktreeStatus();
        }
    }

    private void StartQueuedRefreshes() => _ui.Post(async () => await RunQueuedRefreshesAsync());

    private async Task RunQueuedRefreshesAsync()
    {
        try
        {
            while (!_disposed)
            {
                var kind = _refreshQueue.Take();
                if (kind == RepoChangeKind.None)
                {
                    return;
                }

                var watch = Stopwatch.StartNew();
                try
                {
                    await RefreshForChangeAsync(kind);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception exception) when (RefreshParts.IsReadError(exception))
                {
                    _fileLog?.Error("app", $"Repository watcher refresh: {exception}");
                }

                if (_refreshQueue.Hold() is { } hold)
                {
                    _ui.Observe(EndHoldAsync(hold, watch), "Refresh pause");
                }
            }
        }
        finally
        {
            if (!_disposed && _refreshQueue.Finish())
            {
                StartQueuedRefreshes();
            }
        }
    }

    private async Task EndHoldAsync(int hold, Stopwatch watch)
    {
        // The history load is a part of the refresh. WhenAny does not throw its error.
        await Task.WhenAny(_historyUpdate);
        await Task.Delay(StatusPace.NextDelay(watch.Elapsed, RefreshMode.Slow));
        if (!_disposed && _refreshQueue.EndHold(hold))
        {
            StartQueuedRefreshes();
        }
    }

    public event Action? RefsChanged;

    public event Action? Closed;

    public IEnumerable<string> LocalBranchNames => _allBranches.Select(branch => branch.Name);

    public IReadOnlyList<RefInfo>? GetBrowserRefs() => _refsLoaded ? Array.AsReadOnly(_lastRefs.ToArray()) : null;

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
        _lifetime.Cancel();
        Queued.Drop();
        DialogCommands.Release();
        _refsGeneration++;
        _worktreesGeneration++;
        _submodulesGeneration++;
        _activityTimer.Stop();
        _autoFetchTimer.Stop();
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _historyLabelsCancellation);
        CancelAndDispose(ref _detailsCancellation);
        _staleDetails?.Stop();
        _staleChangesDiff?.Stop();
        CancelAndDispose(ref _fileDiffCancellation);
        FileHistory.Dispose();
        Blame.Dispose();
        CancelAndDispose(ref _changesDiffCancellation);
        CancelAndDispose(ref _searchCancellation);
        CancelAndDispose(ref _filterCancellation);
        CancelAndDispose(ref _pathIndexCancellation);
        CancelAndDispose(ref _eligibilityCancellation);
        CancelAndDispose(ref _amendCancellation);
        _sidebarFilterTimer.Stop();
        Drafts.Stop();
        _searchGeneration++;
        _filterGeneration++;
        _pathIndexDisposed = true;
        _pathIndexBuildRequested = false;
        _watcher.Dispose();
        foreach (var monitor in _worktreeMonitors.Values)
        {
            monitor.Dispose();
        }

        _worktreeMonitors.Clear();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cancellation) =>
        CancellationSources.CancelAndDispose(ref cancellation);

    public int WorktreeActiveThresholdMinutes { get; set; } = Settings.WorktreeSettings.DefaultActiveThresholdMinutes;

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

    public DialogCommandGate DialogCommands { get; }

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

    /// <summary>Ends when the history load and the info refresh of the new tab ended.</summary>
    public Task FirstLoad { get; internal set; } = Task.CompletedTask;

    private SyntaxRepository SyntaxRepository => new(RepoPath, Session.Runner);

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

    public bool IsClosed => _disposed;

    /// <summary>Cancelled when the tab closes. File actions of this tab stop and start nothing after that.</summary>
    public CancellationToken LifetimeToken => _lifetime.Token;

    public async Task WhenIdleAsync()
    {
        while (IsBusy)
        {
            await Task.WhenAll(Progress.WhenIdleAsync(), _pendingCommands.WhenIdleAsync());
        }
    }

    internal TimeSpan QuietCommandWait { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gives a command without a progress sheet a moment to end, so a close does not ask for nothing.</summary>
    /// <returns>False when the tab is still busy.</returns>
    public async Task<bool> WaitForQuietCommandAsync()
    {
        if (!Progress.IsRunning)
        {
            await Task.WhenAny(WhenIdleAsync(), Task.Delay(QuietCommandWait));
        }

        return !IsBusy;
    }

    public Task RunMutatingAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) =>
        RunMutatingAsync(action, refresh: null, cancellationToken);

    public QueuedCommands Queued { get; } = new();

    /// <summary>All commands of the tab wait for a command of another tab.</summary>
    public bool IsOnlyQueued =>
        Queued.Count > 0 && Queued.Count == _pendingCommands.Count && (!Progress.IsRunning || Progress.IsQueued);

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
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Queued.Token);
        Queued.Count++;
        try
        {
            await Session.RunMutatingAsync(
                _ => _ui.InvokeAsync(async () =>
                {
                    // The tab can close between the end of the wait and this call.
                    wait.Token.ThrowIfCancellationRequested();
                    started = true;
                    Queued.Count--;
                    _runningCommands++;
                    if (tracked)
                    {
                        Progress.IsQueued = false;
                    }

                    // Never the token of the wait: a close must not stop git while it writes.
                    await action(cancellationToken);
                    if (refresh is not null)
                    {
                        pending.Dispose();
                        await refresh();
                    }
                }),
                wait.Token);
        }
        finally
        {
            if (!started)
            {
                Queued.Count--;
            }

            if (tracked)
            {
                Progress.IsQueued = false;
            }

            if (started && --_runningCommands == 0 && _historyCheckDeferred)
            {
                _historyCheckDeferred = false;
                // The caller continues first, and it can start the load itself.
                _ui.PostInBackground(ReloadHistoryIfOutdated);
            }
        }
    }

    /// <summary>Runs a command in the queue. The tab shows the new state after it, also when it failed or stopped.</summary>
    public Task RunAndFinishAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken) =>
        RunMutatingAsync(async token =>
        {
            try
            {
                await action(token);
            }
            finally
            {
                await FinishCommandAsync();
            }
        }, cancellationToken);

    /// <returns>The error of the command, or null.</returns>
    public async Task<string?> ExecuteAndRefreshAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await RunAndFinishAsync(action, cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or ArgumentException)
        {
            return UiErrors.Format(exception);
        }
    }
}
