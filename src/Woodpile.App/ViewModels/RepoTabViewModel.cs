using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Git;
using Woodpile.Core.Graph;
using Woodpile.Core.Infra;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Search;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase, IDisposable
{
    private const int BatchSize = 500;
    private const int EligibilityDebounceMs = 300;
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
    private readonly List<BranchItem> _allBranches = [];
    private readonly List<(string Name, string Sha)> _allRemoteRefs = [];
    private readonly List<(string Name, string Sha)> _allTags = [];
    private readonly HashSet<string> _collapsedBranchGroups = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedRemoteGroups = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedTagGroups = new(StringComparer.Ordinal);

    [ObservableProperty]
    private string _sidebarFilter = string.Empty;

    private RepoState _repoState = RepoState.Clean;
    private readonly RepoWatcher _watcher;
    private readonly Dictionary<string, WorktreeItem> _worktreeItemsByPath = new(PathComparer);
    private readonly Dictionary<string, WorktreeMonitor> _worktreeMonitors = new(PathComparer);
    private readonly Dictionary<string, string> _branchWorktrees = new(StringComparer.Ordinal);
    private readonly IPlatformShell _platformShell;
    private readonly AutoFetchCoordinator _autoFetchCoordinator;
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

        _watcher = new RepoWatcher(session.RepoPath, session.GitDir, session.CommonDir);
        _watcher.Changed += OnRepositoryChanged;
        _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _activityTimer.Tick += (_, _) => UpdateAllWorktreeActivityDisplay();
        _activityTimer.Start();
        _autoFetchTimer = new DispatcherTimer();
        _autoFetchTimer.Tick += (_, _) => App.FireAndForget(AutoFetchAsync(), "Auto fetch");
        _sidebarFilterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _sidebarFilterTimer.Tick += (_, _) =>
        {
            _sidebarFilterTimer.Stop();
            ApplySidebarFilter();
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
        if (!_autoFetchCoordinator.TryBegin(commonDir))
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await new RemoteOps(Session.Runner).FetchAsync(
                RepoPath,
                cancellationToken: timeout.Token,
                additionalEnvironment: new Dictionary<string, string> { ["GCM_INTERACTIVE"] = "never" }).ConfigureAwait(false);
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
                catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activityTimer.Stop();
        _autoFetchTimer.Stop();
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);
        CancelAndDispose(ref _changesDiffCancellation);
        CancelAndDispose(ref _searchCancellation);
        CancelAndDispose(ref _pathIndexCancellation);
        CancelAndDispose(ref _eligibilityCancellation);
        _sidebarFilterTimer.Stop();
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

    [ObservableProperty]
    private ObservableCollection<CommitFileItem> _commitFiles = [];

    [ObservableProperty]
    private ObservableCollection<SidebarRefItem> _commitParents = [];

    [ObservableProperty]
    private ObservableCollection<ConflictFileItem> _conflictFiles = [];

    [ObservableProperty]
    private ObservableCollection<FileChangeItem> _stagedChanges = [];

    [ObservableProperty]
    private ObservableCollection<FileChangeItem> _unstagedChanges = [];

    private CancellationTokenSource? _changesDiffCancellation;

    [ObservableProperty]
    private bool _isChangesView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStagedEmpty))]
    [NotifyPropertyChangedFor(nameof(IsWorkingCopyClean))]
    [NotifyPropertyChangedFor(nameof(HasWorkingCopyChanges))]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasStagedChanges;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnstagedEmpty))]
    [NotifyPropertyChangedFor(nameof(IsWorkingCopyClean))]
    [NotifyPropertyChangedFor(nameof(HasWorkingCopyChanges))]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasUnstagedChanges;

    public bool IsStagedEmpty => !HasStagedChanges;

    public bool IsUnstagedEmpty => !HasUnstagedChanges;

    public bool IsWorkingCopyClean => !HasStagedChanges && !HasUnstagedChanges;

    public bool HasWorkingCopyChanges => !IsWorkingCopyClean;

    public bool ShowChangesPlaceholder => IsWorkingCopyClean && !Amend && !HasOperationBanner;

    public bool ShowChangesLists => !ShowChangesPlaceholder;

    public string CleanPlaceholderSubtitle => HasAhead
        ? Ahead == 1 ? "1 commit to push." : $"{Ahead} commits to push."
        : "The working copy is clean.";

    [ObservableProperty]
    private string _stagedHeader = "STAGED";

    [ObservableProperty]
    private string _unstagedHeader = "UNSTAGED";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedChange))]
    [NotifyPropertyChangedFor(nameof(SelectedChangeActionLabel))]
    private FileChangeItem? _selectedChange;

    public event Action? StatusApplied;

    public event Action? SidebarFilterApplied;

    public bool IsApplyingStatus { get; private set; }

    private bool _reloadWorkingDiffAfterStatus;
    private long _lastOwnHistoryReloadAt;

    public bool HasSelectedChange => SelectedChange is not null;

    [ObservableProperty]
    private int _selectedChangeCount;

    public string SelectedChangeActionLabel
    {
        get
        {
            var action = SelectedChange?.IsStaged == true ? "Unstage" : "Stage";
            var count = Math.Max(1, SelectedChangeCount);
            return count > 1 ? $"{action} {count} files" : $"{action} file";
        }
    }

    partial void OnSelectedChangeCountChanged(int value) => OnPropertyChanged(nameof(SelectedChangeActionLabel));

    [ObservableProperty]
    private bool _selectedChangesAllUntracked;

    public string SelectedDiscardActionLabel => SelectedChangesAllUntracked ? "Delete" : "Discard";

    [ObservableProperty]
    private bool _hasSubmoduleChanges;

    [ObservableProperty]
    private string _changesDiffHeader = "Select a file";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _changesDiffLines;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowWorkingDiffActions))]
    private bool _isMultiFileDiff;

    public bool CanShowWorkingDiffActions => !IsMultiFileDiff;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkingDiffHunks))]
    private IReadOnlyList<HunkItem> _workingDiffHunks = [];

    [ObservableProperty]
    private ObservableCollection<SelectableDiffLine> _workingDiffChangedLines = [];

    public bool HasWorkingDiffHunks => WorkingDiffHunks.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartialStagingActionLabel))]
    [NotifyPropertyChangedFor(nameof(CanApplySelectedLines))]
    private int _selectedWorkingDiffLinesCount;

    public bool CanApplySelectedLines => SelectedWorkingDiffLinesCount > 0;

    public string PartialStagingActionLabel =>
        $"{(_workingChange?.IsStaged == true ? "Unstage" : "Stage")} selected lines ({SelectedWorkingDiffLinesCount})";

    [ObservableProperty]
    private string _commitMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _amend;

    [ObservableProperty]
    private string _subjectLengthText = "0/72";

    [ObservableProperty]
    private IBrush _subjectLengthBrush = Brushes.Gray;

    [ObservableProperty]
    private bool _canCommit;

    [ObservableProperty]
    private string _commitButtonText = "Commit (0)";

    [ObservableProperty]
    private string _amendWarning = string.Empty;

    partial void OnCommitMessageChanged(string value)
    {
        var subject = value.Split('\n')[0].TrimEnd('\r');
        SubjectLengthText = $"{subject.Length}/72";
        SubjectLengthBrush = subject.Length > 72 ? Brushes.Red : Brushes.Gray;
        UpdateCommitState();
    }

    partial void OnAmendChanged(bool value)
    {
        if (value)
        {
            App.FireAndForget(LoadAmendInfoAsync(), "Load amend info");
        }
        else
        {
            AmendWarning = string.Empty;
        }

        UpdateCommitState();
    }

    private async Task LoadAmendInfoAsync()
    {
        try
        {
            var operations = new CommitOps(Session.Runner);
            var message = await operations.ReadLastCommitMessageAsync(RepoPath);
            if (!string.IsNullOrWhiteSpace(message) && string.IsNullOrWhiteSpace(CommitMessage))
            {
                CommitMessage = message;
            }

            AmendWarning = await operations.IsHeadOnRemoteAsync(RepoPath)
                ? "Warning: the last commit is already on a remote."
                : string.Empty;
        }
        catch (GitException)
        {
        }
    }

    private void UpdateCommitState()
    {
        CommitButtonText = Amend
            ? StagedChanges.Count > 0 ? "Amend" : "Amend message"
            : $"Commit ({StagedChanges.Count})";
        CanCommit = (StagedChanges.Count > 0 || Amend) && !string.IsNullOrWhiteSpace(CommitMessage);
    }

    public Task<string?> CommitAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            var message = CommitMessage;
            var amend = Amend;
            await new CommitOps(Session.Runner).CommitAsync(RepoPath, message, amend, onOutput, cancellationToken: token);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                CommitMessage = string.Empty;
                Amend = false;
                AmendWarning = string.Empty;
                SelectedChange = null;
            });
        }, cancellationToken);

    private DiffFile? _workingDiffFile;
    private FileChangeItem? _workingChange;
    private IReadOnlyList<FileChangeItem> _selectedChanges = [];
    private IReadOnlyList<CommitFileItem> _selectedCommitFiles = [];
    private bool _suppressSelectedChangeLoad;

    public IReadOnlyList<FileChangeItem> SelectedChanges => _selectedChanges;

    public IReadOnlyList<CommitFileItem> SelectedCommitFiles => _selectedCommitFiles;

    public void SetSelectedChanges(IReadOnlyList<FileChangeItem> changes, FileChangeItem? selected)
    {
        var ordered = changes
            .OrderByDescending(change => change.IsStaged)
            .ToList();
        if (ordered.Count == _selectedChanges.Count
            && ordered.SequenceEqual(_selectedChanges)
            && Equals(SelectedChange, selected))
        {
            return;
        }

        _selectedChanges = ordered;
        if (!Equals(SelectedChange, selected))
        {
            _suppressSelectedChangeLoad = true;
            try
            {
                SelectedChange = selected;
            }
            finally
            {
                _suppressSelectedChangeLoad = false;
            }
        }

        App.FireAndForget(LoadWorkingDiffSelectionAsync(ordered), "Load working diff");
    }

    partial void OnSelectedChangeChanged(FileChangeItem? value)
    {
        if (_suppressSelectedChangeLoad)
        {
            return;
        }

        _selectedChanges = value is null ? [] : [value];
        App.FireAndForget(LoadWorkingDiffSelectionAsync(_selectedChanges), "Load working diff");
    }

    public void SetSelectedCommitFiles(IReadOnlyList<CommitFileItem> files)
    {
        if (files.Count == _selectedCommitFiles.Count && files.SequenceEqual(_selectedCommitFiles))
        {
            return;
        }

        _selectedCommitFiles = files;
        App.FireAndForget(LoadCommitFilesDiffAsync(files), "Load file diff");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasOperationBanner;

    [ObservableProperty]
    private bool _hasConflicts;

    [ObservableProperty]
    private bool _canContinueOperation;

    [ObservableProperty]
    private string _operationBannerText = string.Empty;

    [ObservableProperty]
    private string _fsmonitorStatus = "fsmonitor: off";

    [ObservableProperty]
    private string _commitGraphStatus = "commit-graph: off";

    [ObservableProperty]
    private bool _isHealthBannerVisible;

    [ObservableProperty]
    private bool _isHealthSuggestion;

    [ObservableProperty]
    private string _healthBannerText = string.Empty;

    public bool HealthSuggestionDismissed { get; set; }

    public long HealthStatusDurationMs { get; private set; }

    public string LastHealthReport { get; private set; } = string.Empty;

    public bool LastOptimizationRevertedFsmonitor { get; private set; }

    public HistoryColumnWidths HistoryColumns { get; } = new();

    public bool HasCustomGraphWidth { get; set; }

    [ObservableProperty]
    private int _maxGraphLane = -1;

    [ObservableProperty]
    private ObservableCollection<BranchItem> _branches = [];

    [ObservableProperty]
    private ObservableCollection<SidebarRefItem> _remoteBranches = [];

    [ObservableProperty]
    private ObservableCollection<SidebarRefItem> _tags = [];

    [ObservableProperty]
    private ObservableCollection<StashEntry> _stashes = [];

    public ObservableCollection<WorktreeItem> Worktrees { get; } = [];

    [ObservableProperty]
    private ObservableCollection<SubmoduleItem> _submodules = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private int _changesCount;

    public bool HasChanges => ChangesCount > 0;

    [ObservableProperty]
    private string _branchesHeader = "LOCAL BRANCHES";

    [ObservableProperty]
    private int _branchesCount;

    [ObservableProperty]
    private string _remotesHeader = "REMOTES";

    [ObservableProperty]
    private int _remotesCount;

    [ObservableProperty]
    private string _tagsHeader = "TAGS";

    [ObservableProperty]
    private int _tagsCount;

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
    private string _stashHeader = "STASH";

    [ObservableProperty]
    private int _stashCount;

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private string _upstream = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAhead))]
    [NotifyPropertyChangedFor(nameof(CleanPlaceholderSubtitle))]
    private int _ahead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBehind))]
    private int _behind;

    public bool HasAhead => Ahead > 0;

    public bool HasBehind => Behind > 0;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";

    [ObservableProperty]
    private System.Collections.IList? _historyItems;

    [ObservableProperty]
    private string _historySummary = "Loading history...";

    public bool IsHistoryEmpty => HistorySummary is not "Loading history..." && HistoryItems is not { Count: > 0 };

    partial void OnHistorySummaryChanged(string value) => OnPropertyChanged(nameof(IsHistoryEmpty));

    partial void OnHistoryItemsChanged(System.Collections.IList? value) => OnPropertyChanged(nameof(IsHistoryEmpty));

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isSearchActive;

    [ObservableProperty]
    private bool _isFileSearch;

    public event Action<string?>? SearchStatusChanged;

    partial void OnSearchTextChanged(string value) => ScheduleSearch(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCommit))]
    [NotifyPropertyChangedFor(nameof(ShowCommitMeta))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsPlaceholder))]
    private HistoryRow? _selectedCommit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNormalCommitDetails))]
    [NotifyPropertyChangedFor(nameof(ShowCommitMeta))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsPlaceholder))]
    private bool _isComparingCommits;

    public bool IsNormalCommitDetails => !IsComparingCommits;

    public bool HasSelectedCommit => SelectedCommit is not null;

    public bool ShowCommitMeta => SelectedCommit is not null && !IsComparingCommits;

    public bool ShowDetailsPlaceholder => SelectedCommit is null && !IsComparingCommits;

    private string? _comparisonFromSha;
    private string? _comparisonToSha;

    [ObservableProperty]
    private CommitFileItem? _selectedCommitFile;

    [ObservableProperty]
    private string _commitSubject = "Select a commit";

    [ObservableProperty]
    private string _commitMeta = string.Empty;

    [ObservableProperty]
    private string _commitBody = string.Empty;

    [ObservableProperty]
    private string _diffHeader = "Select a file";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _diffLines;

    [ObservableProperty]
    private ObservableCollection<FileHistoryEntry> _fileHistoryEntries = [];

    [ObservableProperty]
    private bool _isFileHistoryView;

    [ObservableProperty]
    private string _fileHistoryHeader = "History";

    [ObservableProperty]
    private string _fileHistorySummary = string.Empty;

    [ObservableProperty]
    private string _fileHistoryDiffHeader = "Select a commit";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _fileHistoryDiffLines;

    [ObservableProperty]
    private FileHistoryEntry? _selectedFileHistoryEntry;

    private RewriteEligibility? _selectedRewriteEligibility;

    [ObservableProperty]
    private bool _canRewriteSelectedCommit;

    [ObservableProperty]
    private bool _canExecuteRewriteOperations;

    [ObservableProperty]
    private bool _canExecuteFixupSelectedCommit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRewriteBlockedReason))]
    private string _rewriteBlockedReason = string.Empty;

    public bool HasRewriteBlockedReason => RewriteBlockedReason.Length > 0;

    partial void OnSelectedCommitChanged(HistoryRow? value)
    {
        UpdateBranchSelection(value?.Sha);
        if (IsComparingCommits)
        {
            return;
        }

        App.FireAndForget(LoadCommitDetailsAsync(value), "Load commit details");
    }

    private void UpdateBranchSelection(string? sha)
    {
        for (var i = 0; i < Branches.Count; i++)
        {
            var branch = Branches[i];
            var isSelected = !string.IsNullOrEmpty(branch.Sha)
                && string.Equals(branch.Sha, sha, StringComparison.OrdinalIgnoreCase);
            if (branch.IsSelected != isSelected)
            {
                Branches[i] = branch with { IsSelected = isSelected };
            }
        }
    }

    public async Task LoadHistoryAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _historyCancellation);
        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        var token = cancellation.Token;
        CancelAndDispose(ref _searchCancellation);
        _searchGeneration++;

        var historyIndex = new HistoryIndex();
        try
        {
            var headTask = TryReadHeadAsync(token);
            var refsTask = TryReadRefsAsync(token);
            var unpushedTask = TryReadUnpushedAsync(token);
            var worktreesTask = TryReadWorktreesAsync(token);
            var head = await headTask.ConfigureAwait(false);
            var refs = await refsTask.ConfigureAwait(false);
            var unpushed = await unpushedTask.ConfigureAwait(false);
            var worktrees = await worktreesTask.ConfigureAwait(false);
            var worktreeAgents = await ReadWorktreeAgentMapAsync(worktrees, token).ConfigureAwait(false);
            var labelsBySha = BuildRefLabels(refs, head, worktrees, RepoPath, worktreeAgents);
            var source = new HistoryItemsSource(historyIndex, head?.Sha, labelsBySha, HistoryColumns, unpushed);
            string? selectedSha = null;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    selectedSha = SelectedCommit?.Sha;
                    _historySource = source;
                    _activeSearchSource = null;
                    IsSearchActive = false;
                    _selectedBeforeSearch = null;
                    _hadSelectionBeforeSearch = false;
                    SearchStatusChanged?.Invoke(null);
                    ResetCommitComparison();
                    SelectedCommit = null;
                    MaxGraphLane = -1;
                    HistoryItems = source;
                    HistorySummary = "Loading history...";
                }
            });

            if (!ShowAllBranches && head?.Sha is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() => HistorySummary = "0 commits");
                return;
            }

            var scope = ShowAllBranches
                ? HistoryScope.AllBranches
                : HistoryScope.ForCurrentBranch(refs, head);
            var layout = new GraphLayout();
            var batchCommits = new List<Commit>(BatchSize);
            var batchRows = new List<GraphRow>(BatchSize);
            var batchMaxLane = -1;

            await foreach (var commit in Session.ReadHistoryAsync(scope, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                batchCommits.Add(commit);
                var graphRow = layout.AddCommit(commit);
                batchRows.Add(graphRow);
                batchMaxLane = Math.Max(batchMaxLane, MaxLaneOf(graphRow));

                if (batchCommits.Count >= BatchSize)
                {
                    var commitsToAdd = batchCommits;
                    var rowsToAdd = batchRows;
                    var maxLaneToAdd = batchMaxLane;
                    batchCommits = new List<Commit>(BatchSize);
                    batchRows = new List<GraphRow>(BatchSize);
                    batchMaxLane = -1;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        source.AddBatch(commitsToAdd, rowsToAdd);
                        if (maxLaneToAdd > MaxGraphLane)
                        {
                            MaxGraphLane = maxLaneToAdd;
                        }

                        HistorySummary = $"{source.Count:N0} commits";
                    });
                }
            }

            if (batchCommits.Count > 0)
            {
                var commitsToAdd = batchCommits;
                var rowsToAdd = batchRows;
                var maxLaneToAdd = batchMaxLane;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    source.AddBatch(commitsToAdd, rowsToAdd);
                    if (maxLaneToAdd > MaxGraphLane)
                    {
                        MaxGraphLane = maxLaneToAdd;
                    }

                    HistorySummary = $"{source.Count:N0} commits";
                });
            }

            if (!token.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    HistorySummary = source.Count == 1 ? "1 commit" : $"{source.Count:N0} commits";
                    if (selectedSha is not null && SelectedCommit is null)
                    {
                        var selectedIndex = source.IndexOfSha(selectedSha);
                        if (selectedIndex >= 0 && selectedIndex < source.Count)
                        {
                            SelectedCommit = source[selectedIndex] as HistoryRow;
                        }
                    }

                    if (SelectedCommit is null && !ShowAllBranches && head?.Sha is { } headSha)
                    {
                        var headIndex = source.IndexOfSha(headSha);
                        if (headIndex >= 0 && headIndex < source.Count)
                        {
                            SelectedCommit = source[headIndex] as HistoryRow;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(SearchText))
                    {
                        ScheduleSearch(SearchText);
                    }
                });

                if (!token.IsCancellationRequested)
                {
                    Dispatcher.UIThread.Post(StartPathIndexBuild);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistorySummary = $"History unavailable: {exception.Message}";
                }
            });
        }
        catch (Exception exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistorySummary = $"History unavailable: {exception.Message}";
                }
            });
        }
    }

    private async Task RefreshForChangeAsync(RepoChangeKind kind)
    {
        if ((kind & RepoChangeKind.Status) != 0)
        {
            await RefreshStatusAsync();
        }

        if ((kind & RepoChangeKind.Worktrees) != 0)
        {
            await RefreshWorktreesAsync();
        }

        if ((kind & RepoChangeKind.Refs) != 0)
        {
            var refsChanged = await RefreshRefsAsync();
            if (refsChanged && Environment.TickCount64 - _lastOwnHistoryReloadAt >= 1000)
            {
                CancelHistoryLoad();
                App.FireAndForget(LoadHistoryAsync(), "Load history");
            }
        }

        if ((kind & RepoChangeKind.Submodules) != 0)
        {
            await RefreshSubmodulesAsync();
        }
    }

    public async Task RefreshInfoAsync(CancellationToken cancellationToken = default)
    {
        _bulkInfoRefresh = true;
        try
        {
            await RefreshStatusAsync(cancellationToken);
            await RefreshWorktreesAsync(cancellationToken);
            await RefreshRefsAsync(cancellationToken);
            await RefreshSubmodulesAsync(cancellationToken);
        }
        finally
        {
            _bulkInfoRefresh = false;
        }

        if (_refsLoaded)
        {
            ApplySidebarFilter();
        }
    }

    public async Task RefreshStatusAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_statusGeneration;
        var statusWatch = Stopwatch.StartNew();
        var status = await Session.ReadStatusAsync(IgnoreDirtySubmodules, cancellationToken);
        statusWatch.Stop();
        if (generation != _statusGeneration)
        {
            return;
        }

        _lastStatus = status;
        ApplyStatus(status);
        UpdateCurrentWorktreeStatus(status);
        UpdateRewriteState();
        if (!_healthChecked)
        {
            _healthChecked = true;
            App.FireAndForget(CheckRepositoryHealthAsync(statusWatch.ElapsedMilliseconds), "Repository health check");
        }
    }

    private void ApplyStatus(RepoStatus status)
    {
        BranchName = status.Branch ?? "detached HEAD";
        Upstream = status.Upstream ?? string.Empty;
        Ahead = status.Ahead;
        Behind = status.Behind;
        _repoState = status.State;
        var changedFileCount = CountChangedFiles(status.Changes);
        ChangesCount = changedFileCount;
        ChangesSummary = changedFileCount == 1
            ? "1 changed file"
            : $"{changedFileCount} changed files";

        var selectedPath = SelectedChange?.Path;
        IsApplyingStatus = true;
        try
        {
            var staged = new List<FileChangeItem>();
            var unstaged = new List<FileChangeItem>();
            var conflicts = new List<ConflictFileItem>();
            foreach (var change in status.Changes)
            {
                var item = new FileChangeItem(change.Path, change.OldPath, StatusLetter(change.Status), change.IsStaged);
                if (change.IsStaged)
                {
                    staged.Add(item);
                }
                else
                {
                    unstaged.Add(item);
                }

                if (change.Status == FileChangeStatus.Unmerged)
                {
                    conflicts.Add(new ConflictFileItem(change.Path));
                }
            }

            StagedChanges = new ObservableCollection<FileChangeItem>(staged);
            UnstagedChanges = new ObservableCollection<FileChangeItem>(unstaged);
            ConflictFiles = new ObservableCollection<ConflictFileItem>(conflicts);
        }
        finally
        {
            IsApplyingStatus = false;
        }

        HasStagedChanges = StagedChanges.Count > 0;
        HasUnstagedChanges = UnstagedChanges.Count > 0;
        StagedHeader = $"STAGED ({StagedChanges.Count})";
        UnstagedHeader = $"UNSTAGED ({UnstagedChanges.Count})";
        UpdateCommitState();

        var reloadWorkingDiff = _reloadWorkingDiffAfterStatus;
        _reloadWorkingDiffAfterStatus = false;
        if (selectedPath is null)
        {
            SelectedChange = null;
        }
        else
        {
            var replacement = StagedChanges.FirstOrDefault(item => string.Equals(item.Path, selectedPath, StringComparison.Ordinal))
                ?? UnstagedChanges.FirstOrDefault(item => string.Equals(item.Path, selectedPath, StringComparison.Ordinal));
            if (replacement is null)
            {
                SelectedChange = null;
            }
            else if (!Equals(replacement, SelectedChange))
            {
                SelectedChange = replacement;
            }
            else
            {
                _workingChange = replacement;
                if (reloadWorkingDiff)
                {
                    App.FireAndForget(LoadWorkingDiffAsync(replacement), "Load working diff");
                }
            }
        }

        HasConflicts = ConflictFiles.Count > 0;
        HasOperationBanner = status.State != RepoState.Clean || HasConflicts;
        CanContinueOperation = status.State != RepoState.Clean && !HasConflicts;
        OperationBannerText = status.State switch
        {
            RepoState.Merging => $"Merging: {ConflictFiles.Count} conflict(s)",
            RepoState.Rebasing => $"Rebasing: {ConflictFiles.Count} conflict(s)",
            RepoState.CherryPicking => $"Cherry-picking: {ConflictFiles.Count} conflict(s)",
            RepoState.Reverting => $"Reverting: {ConflictFiles.Count} conflict(s)",
            _ => HasConflicts ? $"Conflicts: {ConflictFiles.Count}" : string.Empty,
        };

        UpdateCurrentBranchInBranches(status);
        StatusApplied?.Invoke();
    }

    private void UpdateCurrentBranchInBranches(RepoStatus status)
    {
        if (!_refsLoaded)
        {
            return;
        }

        var changed = false;
        for (var i = 0; i < _allBranches.Count; i++)
        {
            var branch = _allBranches[i];
            var isCurrent = status.Branch is not null
                && string.Equals(branch.Name, status.Branch, StringComparison.Ordinal);
            var updated = branch;
            if (updated.IsCurrent != isCurrent)
            {
                updated = updated with { IsCurrent = isCurrent };
            }

            if (isCurrent
                && (updated.Ahead != status.Ahead
                    || updated.Behind != status.Behind
                    || !string.Equals(updated.Upstream, status.Upstream, StringComparison.Ordinal)))
            {
                updated = updated with
                {
                    Upstream = status.Upstream,
                    Ahead = status.Ahead,
                    Behind = status.Behind,
                };
            }

            if (!Equals(updated, branch))
            {
                _allBranches[i] = updated;
                changed = true;
            }
        }

        if (changed && !_bulkInfoRefresh)
        {
            UpdateCurrentBranchRows();
        }
    }

    private void UpdateCurrentBranchRows()
    {
        if (Branches.Count == 0)
        {
            return;
        }

        var currentNames = _allBranches.Where(branch => branch.IsCurrent)
            .Select(branch => branch.Name)
            .ToHashSet(StringComparer.Ordinal);
        var branchByName = _allBranches.ToDictionary(branch => branch.Name, StringComparer.Ordinal);
        for (var i = 0; i < Branches.Count; i++)
        {
            var visible = Branches[i];
            if (visible.IsGroup)
            {
                if (!visible.IsExpanded && visible.FullPath.Length > 0)
                {
                    var groupIsCurrent = currentNames.Any(name => name.StartsWith(visible.FullPath, StringComparison.Ordinal));
                    if (visible.IsCurrent != groupIsCurrent)
                    {
                        Branches[i] = visible with { IsCurrent = groupIsCurrent };
                    }
                }

                continue;
            }

            if (!branchByName.TryGetValue(visible.Name, out var branch))
            {
                continue;
            }

            var updated = visible with
            {
                IsCurrent = branch.IsCurrent,
                Upstream = branch.Upstream,
                Ahead = branch.Ahead,
                Behind = branch.Behind,
            };
            if (!Equals(updated, visible))
            {
                Branches[i] = updated;
            }
        }
    }

    private void UpdateCurrentWorktreeStatus(RepoStatus status)
    {
        var path = NormalizePath(RepoPath);
        if (!_worktreeItemsByPath.TryGetValue(path, out var item))
        {
            return;
        }

        var changesCount = CountChangedFiles(status.Changes);
        item.ChangesCount = changesCount;
        item.ChangesText = FormatChangesCount(changesCount);
        if (_worktreeMonitors.TryGetValue(path, out var monitor))
        {
            monitor.LastChangesCount = changesCount;
            monitor.LastStatusUtc = DateTime.UtcNow;
        }
    }

    public async Task RefreshWorktreesAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_worktreesGeneration;
        var worktrees = await TryReadWorktreesAsync(cancellationToken);
        if (generation != _worktreesGeneration)
        {
            return;
        }

        var status = _lastStatus;
        if (status is null)
        {
            status = await Session.ReadStatusAsync(IgnoreDirtySubmodules, cancellationToken);
            if (generation != _worktreesGeneration)
            {
                return;
            }
        }

        await UpdateWorktreeItemsAsync(worktrees, _lastStatus ?? status, generation, cancellationToken);
        if (generation != _worktreesGeneration)
        {
            return;
        }

        if (UpdateBranchWorktreeMap(worktrees) && _refsLoaded && !_bulkInfoRefresh)
        {
            ApplySidebarFilter();
        }
    }

    public async Task<bool> RefreshRefsAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_refsGeneration;
        var snapshot = await Session.ReadRefsSnapshotAsync(cancellationToken);
        if (generation != _refsGeneration)
        {
            return false;
        }

        var changed = !_refsLoaded || !string.Equals(snapshot.RawOutput, _lastRefsOutput, StringComparison.Ordinal);
        if (changed)
        {
            _lastRefsOutput = snapshot.RawOutput;
            _refsLoaded = true;
            BuildRefLists(snapshot.Refs);
            if (!_bulkInfoRefresh)
            {
                ApplySidebarFilter();
            }
        }

        await RefreshStashesAsync(generation, cancellationToken);
        return changed;
    }

    private void BuildRefLists(IReadOnlyList<RefInfo> refs)
    {
        _allBranches.Clear();
        _allRemoteRefs.Clear();
        _allTags.Clear();
        var currentBranch = _lastStatus?.Branch;
        foreach (var reference in refs)
        {
            if (reference.Kind == RefKind.LocalBranch)
            {
                _allBranches.Add(new BranchItem(
                    reference.Name,
                    reference.IsCurrent
                        || (currentBranch is not null && string.Equals(reference.Name, currentBranch, StringComparison.Ordinal)),
                    Sha: reference.TargetSha,
                    Upstream: reference.Upstream,
                    Ahead: reference.Ahead,
                    Behind: reference.Behind));
            }
            else if (reference.Kind == RefKind.RemoteBranch && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
            {
                _allRemoteRefs.Add((reference.Name, reference.TargetSha));
            }
            else if (reference.Kind == RefKind.Tag)
            {
                _allTags.Add((reference.Name, reference.TargetSha));
            }
        }

        _allBranches.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _allRemoteRefs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _allTags.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    private async Task RefreshStashesAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            var stashes = await new StashOps(Session.Runner).ListAsync(RepoPath, cancellationToken);
            if (generation != _refsGeneration)
            {
                return;
            }

            Stashes = new ObservableCollection<StashEntry>(stashes);
            StashHeader = $"STASH ({Stashes.Count})";
            StashCount = Stashes.Count;
        }
        catch (GitException)
        {
            if (generation != _refsGeneration)
            {
                return;
            }

            Stashes = [];
            StashHeader = "STASH";
            StashCount = 0;
        }
    }

    private async Task RefreshSubmodulesAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_submodulesGeneration;
        try
        {
            var submodules = await Session.ReadSubmodulesAsync(cancellationToken);
            if (generation != _submodulesGeneration)
            {
                return;
            }

            var items = submodules
                .Select(submodule => new SubmoduleItem(submodule.Path, submodule.Sha, submodule.State))
                .ToList();
            Submodules = new ObservableCollection<SubmoduleItem>(items);
            SubmodulesHeader = $"SUBMODULES ({Submodules.Count})";
            SubmodulesCount = Submodules.Count;
            HasSubmoduleChanges = submodules.Any(submodule =>
                submodule.State is SubmoduleState.Modified or SubmoduleState.Conflict);
        }
        catch (GitException)
        {
            if (generation != _submodulesGeneration)
            {
                return;
            }

            HasSubmoduleChanges = false;
        }
    }

    private async Task CheckRepositoryHealthAsync(long statusDurationMs)
    {
        try
        {
            var health = await new RepositoryHealthOps(Session.Runner).ReadAsync(RepoPath);
            ApplyHealth(health);
            HealthStatusDurationMs = statusDurationMs;
            var allowFsmonitor = !OperatingSystem.IsLinux();
            var hasMissingOptimization = !health.UntrackedCacheEnabled
                || !health.HasCommitGraph
                || (allowFsmonitor && !health.FsmonitorEnabled);
            if (hasMissingOptimization
                && statusDurationMs > HealthSuggestionThresholdMs
                && !HealthSuggestionDismissed)
            {
                HealthBannerText = $"This repository can be faster — git status took {statusDurationMs:N0} ms.";
                IsHealthSuggestion = true;
                IsHealthBannerVisible = true;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            (Avalonia.Application.Current as App)?.LogCritical("Repository health check", exception);
        }
    }

    private void ApplyHealth(RepositoryHealth health)
    {
        FsmonitorStatus = $"fsmonitor: {(health.FsmonitorEnabled ? "on" : "off")}";
        CommitGraphStatus = $"commit-graph: {(health.HasCommitGraph ? "on" : "off")}";
    }

    public void DismissHealthSuggestion()
    {
        HealthSuggestionDismissed = true;
        IsHealthBannerVisible = false;
        IsHealthSuggestion = false;
    }

    public void CloseHealthBanner()
    {
        IsHealthBannerVisible = false;
        IsHealthSuggestion = false;
    }

    public async Task<string?> OptimizeRepositoryAsync(
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        LastHealthReport = string.Empty;
        LastOptimizationRevertedFsmonitor = false;
        try
        {
            RepositoryHealthOptimizationResult? result = null;
            await Session.RunMutatingAsync(async token =>
            {
                result = await new RepositoryHealthOps(Session.Runner).OptimizeAsync(
                    RepoPath,
                    !OperatingSystem.IsLinux(),
                    HealthStatusDurationMs,
                    onOutput,
                    cancellationToken: token);
                await RefreshInfoAsync(token);
            }, cancellationToken);

            if (result is not null)
            {
                ApplyHealth(result.Health);
                HealthStatusDurationMs = result.StatusAfterMs;
                var report = $"Repository optimized: git status {result.StatusBeforeMs:N0} ms → {result.StatusAfterMs:N0} ms.";
                if (result.FsmonitorReverted)
                {
                    LastOptimizationRevertedFsmonitor = true;
                    report += $" fsmonitor was turned off again because status slowed from {result.FsmonitorBeforeMs:N0} ms to {result.FsmonitorAfterMs:N0} ms.";
                }

                LastHealthReport = report;
                HealthBannerText = report;
                IsHealthSuggestion = false;
                IsHealthBannerVisible = true;
            }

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

    private void UpdateRewriteState()
    {
        var eligibility = _selectedRewriteEligibility;
        if (eligibility is null)
        {
            CanRewriteSelectedCommit = false;
            CanExecuteRewriteOperations = false;
            CanExecuteFixupSelectedCommit = false;
            RewriteBlockedReason = string.Empty;
            return;
        }

        var repositoryReason = _repoState != RepoState.Clean
            ? "Finish or abort the current merge/rebase before rewriting history."
            : null;
        CanRewriteSelectedCommit = eligibility.CanRewrite;
        CanExecuteRewriteOperations = eligibility.CanRewrite;
        CanExecuteFixupSelectedCommit = eligibility.CanRewrite && !eligibility.IsRoot;
        RewriteBlockedReason = eligibility.CanRewrite
            ? repositoryReason ?? string.Empty
            : eligibility.Reason ?? string.Empty;
    }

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
            item.ActivityGlyph = string.Empty;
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
        item.ActivityGlyph = isActive ? "●" : "■";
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

        var watcher = new WorktreeWatcher(path);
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
        if (!_worktreeMonitors.TryGetValue(path, out var monitor) || monitor.StatusScheduled)
        {
            return;
        }

        var elapsed = DateTime.UtcNow - monitor.LastStatusUtc;
        var delay = elapsed >= TimeSpan.FromSeconds(5) ? TimeSpan.Zero : TimeSpan.FromSeconds(5) - elapsed;
        monitor.StatusScheduled = true;
        var cancellation = new CancellationTokenSource();
        var delayToken = cancellation.Token;
        monitor.SetDelayCancellation(cancellation);
        App.FireAndForget(
            Task.Run(async () =>
            {
                try
                {
                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay, delayToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    monitor.StatusScheduled = false;
                    if (!_worktreeMonitors.TryGetValue(path, out var current) || !ReferenceEquals(current, monitor))
                    {
                        return;
                    }

                    await RefreshWorktreeStatusAsync(path);
                });
            }),
            "Worktree status refresh");
    }

    private async Task RefreshWorktreeStatusAsync(string path)
    {
        if (!_worktreeMonitors.TryGetValue(path, out var monitor))
        {
            return;
        }

        try
        {
            var operations = new WorktreeOps(Session.Runner);
            var status = await operations.ReadStatusAsync(path);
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

    private static string FormatChangesCount(int count) => count switch
    {
        0 => "0 changes",
        1 => "1 change",
        _ => $"{count} changes",
    };

    private static int CountChangedFiles(IReadOnlyList<FileChange> changes)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            paths.Add(change.Path);
        }

        return paths.Count;
    }

    private static string FolderName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private sealed class WorktreeMonitor : IDisposable
    {
        public WorktreeMonitor(string path, WorktreeWatcher watcher)
        {
            Path = path;
            Watcher = watcher;
        }

        public string Path { get; }

        public WorktreeWatcher Watcher { get; }

        public DateTime LastStatusUtc { get; set; } = DateTime.MinValue;

        public int? LastChangesCount { get; set; }

        public DateTimeOffset? LastActivity { get; set; }

        public bool StatusScheduled { get; set; }

        private CancellationTokenSource? _delayCancellation;

        public void SetDelayCancellation(CancellationTokenSource cancellation)
        {
            CancelAndDispose(ref _delayCancellation);
            _delayCancellation = cancellation;
        }

        public void Dispose()
        {
            CancelAndDispose(ref _delayCancellation);
            Watcher.Dispose();
        }
    }

    public Task<string?> UpdateSubmodulesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new SubmoduleOps(Session.Runner).UpdateAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public RewriteOperationResult? LastRewriteResult { get; private set; }

    public Task<string?> CreateStashAsync(string? message, bool includeUntracked, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new StashOps(Session.Runner).CreateAsync(RepoPath, message, includeUntracked, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> ApplyStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                await new StashOps(Session.Runner).ApplyAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token);
            },
            cancellationToken);

    public Task<string?> PopStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                await new StashOps(Session.Runner).PopAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token);
            },
            cancellationToken);

    public Task<string?> DropStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new StashOps(Session.Runner).DropAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token),
            cancellationToken);

    public Task<string?> RewordCommitAsync(string sha, string message, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).RewordAsync(RepoPath, sha, message, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> FixupCommitAsync(string sha, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).FixupAsync(RepoPath, sha, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DropCommitAsync(string sha, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).DropAsync(RepoPath, sha, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<RewriteEligibility> CheckRewriteEligibilityAsync(HistoryRow row, CancellationToken cancellationToken = default) =>
        new RewriteOps(Session.Runner).CheckEligibilityAsync(RepoPath, row.Sha, cancellationToken);

    private async Task<string?> ExecuteRewriteOperationAsync(
        Func<CancellationToken, Task<RewriteOperationResult>> action,
        CancellationToken cancellationToken)
    {
        LastRewriteResult = null;
        RewriteOperationResult? result = null;
        var error = await ExecuteAndRefreshAsync(
            async token =>
            {
                result = await action(token);
                LastRewriteResult = result;
            },
            cancellationToken);
        return error ?? result?.AutostashConflictMessage;
    }

    public async Task PruneOldRewriteBackupsAsync()
    {
        try
        {
            await Session.RunMutatingAsync(
                async token =>
                {
                    await new RewriteOps(Session.Runner).PruneOldBackupsAsync(RepoPath, cancellationToken: token);
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
        }
    }

    public async Task<IReadOnlyList<RewriteBackup>> GetRewriteBackupsAsync()
    {
        try
        {
            return await new RewriteOps(Session.Runner).ListBackupsAsync(RepoPath).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return [];
        }
    }

    public Task<string?> UndoRewriteAsync(string backupRef, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).UndoBackupAsync(RepoPath, backupRef, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DeleteRewriteBackupAsync(string backupRef, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).DeleteBackupAsync(RepoPath, backupRef, token), cancellationToken);

    public Task<string?> SetWorktreeLockedAsync(string path, bool locked, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => locked
                ? new WorktreeOps(Session.Runner).LockAsync(RepoPath, path, onOutput, cancellationToken: token)
                : new WorktreeOps(Session.Runner).UnlockAsync(RepoPath, path, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> PruneWorktreesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new WorktreeOps(Session.Runner).PruneAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> StageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DiscardChangesAsync(IReadOnlyList<FileChangeItem> items, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(async token =>
        {
            if (items.Any(item => item.IsStaged))
            {
                throw new InvalidOperationException("Unstage staged files before discarding them.");
            }

            var tracked = items.Where(item => item.Status != '?').Select(item => item.Path).ToList();
            if (tracked.Count > 0)
            {
                await new IndexOps(Session.Runner).RestoreWorktreeAsync(RepoPath, tracked, onOutput, cancellationToken: token);
                return;
            }

            await Task.Run(async () =>
            {
                foreach (var item in items.Where(item => item.Status == '?'))
                {
                    token.ThrowIfCancellationRequested();
                    var fullPath = ToFullPath(item.Path);
                    if (item.Path.EndsWith('/') || item.Path.EndsWith('\\'))
                    {
                        var files = await Session.ReadUntrackedFilesAsync(item.Path, token);
                        foreach (var file in files)
                        {
                            token.ThrowIfCancellationRequested();
                            _platformShell.DeleteToRecycleBin(ToFullPath(file));
                        }

                        DeleteEmptyDirectories(fullPath);
                    }
                    else
                    {
                        _platformShell.DeleteToRecycleBin(fullPath);
                    }
                }
            }, token);
        }, cancellationToken);

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static void DeleteEmptyDirectories(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            DeleteEmptyDirectories(directory);
        }

        if (!Directory.EnumerateFileSystemEntries(path).Any())
        {
            Directory.Delete(path, recursive: false);
        }
    }

    public Task<string?> DiscardAllChangesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).RestoreAllWorktreeAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DiscardHunkAsync(int hunkIndex, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            if (change.IsStaged)
            {
                throw new InvalidOperationException("Select an unstaged file to discard a hunk.");
            }

            var patch = PatchBuilder.BuildHunk(file, hunkIndex, reverse: false);
            await new IndexOps(Session.Runner).ApplyPatchToWorktreeAsync(RepoPath, patch, reverse: true, onOutput: onOutput, cancellationToken: token);
            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task<string?> StageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> ApplyHunkAsync(int hunkIndex, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            var reverse = change.IsStaged;
            var patch = PatchBuilder.BuildHunk(file, hunkIndex, reverse);
            await new IndexOps(Session.Runner).ApplyPatchToIndexAsync(RepoPath, patch, reverse, onOutput, cancellationToken: token);
            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task<string?> ApplySelectedLinesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        var selectedGroups = WorkingDiffChangedLines
            .Where(line => line.IsSelected)
            .GroupBy(line => line.HunkIndex)
            .Select(group => (HunkIndex: group.Key, LineIndexes: group.Select(line => line.LineIndex).ToHashSet()))
            .ToList();
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            var reverse = change.IsStaged;
            if (selectedGroups.Count == 0)
            {
                throw new InvalidOperationException("Select at least one changed line.");
            }

            var index = new IndexOps(Session.Runner);
            foreach (var group in selectedGroups)
            {
                var patch = PatchBuilder.Build(file, group.HunkIndex, group.LineIndexes, reverse);
                await index.ApplyPatchToIndexAsync(RepoPath, patch, reverse, onOutput, cancellationToken: token);
            }

            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task RunMutatingAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) =>
        Session.RunMutatingAsync(
            token => Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await action(token);
            }),
            cancellationToken);

    private async Task<string?> ExecuteIndexOperationAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        await RunMutatingAsync(async token =>
        {
            await action(token);
            await RefreshInfoAsync(token);
        }, cancellationToken);
        return null;
    }

    private Task LoadWorkingDiffAsync(FileChangeItem? change) =>
        LoadWorkingDiffSelectionAsync(change is null ? [] : [change]);

    private async Task LoadWorkingDiffSelectionAsync(IReadOnlyList<FileChangeItem> changes)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _changesDiffCancellation);
        ChangesDiffLines = null;
        WorkingDiffHunks = [];
        WorkingDiffChangedLines = [];
        SelectedWorkingDiffLinesCount = 0;
        _workingDiffFile = null;
        IsMultiFileDiff = false;
        if (changes.Count == 0)
        {
            _workingChange = null;
            OnPropertyChanged(nameof(PartialStagingActionLabel));
            ChangesDiffHeader = "Select a file";
            return;
        }

        if (changes.Count == 1)
        {
            _workingChange = changes[0];
            OnPropertyChanged(nameof(PartialStagingActionLabel));
            await LoadSingleWorkingDiffAsync(changes[0]);
            return;
        }

        _workingChange = null;
        OnPropertyChanged(nameof(PartialStagingActionLabel));
        IsMultiFileDiff = true;
        ChangesDiffHeader = $"{changes.Count} files selected";
        var cancellation = new CancellationTokenSource();
        _changesDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var lines = new List<DiffLine>();
            var totalLines = 0;
            var notShown = 0;
            for (var i = 0; i < changes.Count; i++)
            {
                if (i >= MultiFileMaxFiles || totalLines >= MultiFileMaxLines)
                {
                    notShown = changes.Count - i;
                    break;
                }

                token.ThrowIfCancellationRequested();
                var change = changes[i];
                var fileLines = await BuildWorkingFileDiffLinesAsync(change, token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, change.DisplayPath));
                var available = MultiFileMaxLines - totalLines;
                if (fileLines.Count > available)
                {
                    lines.AddRange(fileLines.Take(available));
                    totalLines = MultiFileMaxLines;
                    notShown = changes.Count - i - 1;
                    break;
                }

                lines.AddRange(fileLines);
                totalLines += fileLines.Count;
            }

            if (notShown > 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, $"\u2026 {notShown} more files not shown"));
            }

            if (!token.IsCancellationRequested)
            {
                ChangesDiffLines = lines;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            ChangesDiffHeader = $"Failed to load diff: {exception.Message}";
            ChangesDiffLines = [];
        }
    }

    private async Task LoadSingleWorkingDiffAsync(FileChangeItem change)
    {
        ChangesDiffHeader = change.DisplayPath;
        var cancellation = new CancellationTokenSource();
        _changesDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            if (!change.IsStaged && change.Status == '?')
            {
                if (change.Path.EndsWith('/') || change.Path.EndsWith('\\'))
                {
                    ChangesDiffHeader = $"{change.Path} (untracked folder)";
                    ChangesDiffLines = [];
                    return;
                }

                await LoadPlainTextFileAsync(change.Path, change.Path, DiffLineKind.Added, token);
                return;
            }

            if (change.Status == 'U')
            {
                await LoadPlainTextFileAsync(
                    change.Path,
                    $"{change.Path} (Conflict — resolve in editor)",
                    DiffLineKind.Context,
                    token);
                return;
            }

            var submoduleOps = new SubmoduleOps(Session.Runner);
            if (await submoduleOps.IsSubmoduleAsync(RepoPath, change.Path, token))
            {
                var submoduleChange = await submoduleOps.ReadChangeAsync(RepoPath, change.Path, change.IsStaged, token);
                token.ThrowIfCancellationRequested();
                var oldShort = submoduleChange.OldSha.Length >= 7 ? submoduleChange.OldSha[..7] : submoduleChange.OldSha;
                var newShort = submoduleChange.NewSha.Length >= 7 ? submoduleChange.NewSha[..7] : submoduleChange.NewSha;
                ChangesDiffHeader = $"{change.Path} (submodule {oldShort} -> {newShort})";
                var submoduleLines = new List<DiffLine>
                {
                    new(DiffLineKind.Added, null, null, $"submodule pointer: {submoduleChange.OldSha} -> {submoduleChange.NewSha}"),
                };
                foreach (var commit in submoduleChange.Commits)
                {
                    submoduleLines.Add(new DiffLine(DiffLineKind.Added, null, null, $"  {commit}"));
                }

                ChangesDiffLines = submoduleLines;
                return;
            }

            var files = await Session.ReadWorkingDiffAsync(change.Path, staged: change.IsStaged, oldPath: change.OldPath, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            var diffFile = files.FirstOrDefault();
            if (diffFile is null)
            {
                ChangesDiffHeader = $"{change.DisplayPath} (no diff)";
                ChangesDiffLines = [];
                return;
            }

            if (diffFile.IsBinary)
            {
                ChangesDiffHeader = change.DisplayPath;
                ChangesDiffLines =
                [
                    new DiffLine(DiffLineKind.Message, null, null, await FormatWorkingBinaryMessageAsync(change, diffFile, token)),
                ];
                return;
            }

            _workingDiffFile = diffFile;
            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? string.Empty;
                ChangesDiffHeader = change.DisplayPath;
                ChangesDiffLines =
                [
                    new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {oldPath}. No content changes."),
                ];
                return;
            }

            var diffLines = new List<DiffLine>();
            var hunkItems = new List<HunkItem>(diffFile.Hunks.Count);
            var selectableLines = new List<SelectableDiffLine>();
            for (var hunkIndex = 0; hunkIndex < diffFile.Hunks.Count; hunkIndex++)
            {
                var hunk = diffFile.Hunks[hunkIndex];
                var action = change.IsStaged ? "Unstage" : "Stage";
                hunkItems.Add(new HunkItem(hunkIndex, $"{action} hunk {hunkIndex + 1}"));
                for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
                {
                    var line = hunk.Lines[lineIndex];
                    diffLines.Add(line);
                    if (line.Kind is DiffLineKind.Added or DiffLineKind.Removed)
                    {
                        var prefix = line.Kind == DiffLineKind.Added ? "+" : "-";
                        var selectableLine = new SelectableDiffLine(
                            hunkIndex,
                            lineIndex,
                            $"{prefix} {line.Text.TrimEnd('\r')}");
                        selectableLine.PropertyChanged += OnWorkingDiffLinePropertyChanged;
                        selectableLines.Add(selectableLine);
                    }
                }
            }

            WorkingDiffHunks = hunkItems;
            WorkingDiffChangedLines = new ObservableCollection<SelectableDiffLine>(selectableLines);
            ChangesDiffLines = diffLines;
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            ChangesDiffHeader = $"Failed to load diff: {exception.Message}";
            ChangesDiffLines = [];
        }
    }

    private async Task<List<DiffLine>> BuildWorkingFileDiffLinesAsync(FileChangeItem change, CancellationToken token)
    {
        var lines = new List<DiffLine>();
        try
        {
            if (!change.IsStaged && change.Status == '?')
            {
                if (change.Path.EndsWith('/') || change.Path.EndsWith('\\'))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Untracked folder"));
                    return lines;
                }

                var fullPath = Path.Combine(RepoPath, change.Path);
                if (!File.Exists(fullPath))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Missing file"));
                    return lines;
                }

                var info = new FileInfo(fullPath);
                if (info.Length > 1024 * 1024)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "File larger than 1 MB"));
                    return lines;
                }

                var bytes = await File.ReadAllBytesAsync(fullPath, token);
                if (bytes.AsSpan().IndexOf((byte)0) >= 0)
                {
                    lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                    return lines;
                }

                var text = System.Text.Encoding.UTF8.GetString(bytes);
                var textLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                for (var i = 0; i < textLines.Length; i++)
                {
                    if (i == textLines.Length - 1 && textLines[i].Length == 0)
                    {
                        continue;
                    }

                    lines.Add(new DiffLine(DiffLineKind.Added, null, i + 1, textLines[i]));
                }

                return lines;
            }

            if (change.Status == 'U')
            {
                var fullPath = Path.Combine(RepoPath, change.Path);
                if (!File.Exists(fullPath))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Conflict — resolve in editor (missing file)"));
                    return lines;
                }

                var info = new FileInfo(fullPath);
                if (info.Length > 1024 * 1024)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Conflict — file larger than 1 MB"));
                    return lines;
                }

                var bytes = await File.ReadAllBytesAsync(fullPath, token);
                if (bytes.AsSpan().IndexOf((byte)0) >= 0)
                {
                    lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                    return lines;
                }

                var text = System.Text.Encoding.UTF8.GetString(bytes);
                var textLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                for (var i = 0; i < textLines.Length; i++)
                {
                    if (i == textLines.Length - 1 && textLines[i].Length == 0)
                    {
                        continue;
                    }

                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, textLines[i]));
                }

                return lines;
            }

            var submoduleOps = new SubmoduleOps(Session.Runner);
            if (await submoduleOps.IsSubmoduleAsync(RepoPath, change.Path, token))
            {
                var submoduleChange = await submoduleOps.ReadChangeAsync(RepoPath, change.Path, change.IsStaged, token);
                token.ThrowIfCancellationRequested();
                lines.Add(new DiffLine(DiffLineKind.Added, null, null, $"submodule pointer: {submoduleChange.OldSha} -> {submoduleChange.NewSha}"));
                foreach (var commit in submoduleChange.Commits)
                {
                    lines.Add(new DiffLine(DiffLineKind.Added, null, null, $"  {commit}"));
                }

                return lines;
            }

            var files = await Session.ReadWorkingDiffAsync(change.Path, staged: change.IsStaged, oldPath: change.OldPath, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            var diffFile = files.FirstOrDefault();
            if (diffFile is null)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, "No diff"));
                return lines;
            }

            if (diffFile.IsBinary)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                return lines;
            }

            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? string.Empty;
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {oldPath}. No content changes."));
                return lines;
            }

            foreach (var hunk in diffFile.Hunks)
            {
                lines.AddRange(hunk.Lines);
            }
        }
        catch (GitException exception)
        {
            lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Failed to load diff: {exception.Message}"));
        }

        return lines;
    }

    private async Task LoadPlainTextFileAsync(
        string path,
        string header,
        DiffLineKind lineKind,
        CancellationToken token)
    {
        ChangesDiffHeader = header;
        var fullPath = Path.Combine(RepoPath, path);
        if (!File.Exists(fullPath))
        {
            ChangesDiffHeader = $"{path} (missing)";
            ChangesDiffLines = [];
            return;
        }

        var info = new FileInfo(fullPath);
        if (info.Length > 1024 * 1024)
        {
            ChangesDiffHeader = $"{path} (file larger than 1 MB)";
            ChangesDiffLines = [];
            return;
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, token);
        if (bytes.AsSpan().IndexOf((byte)0) >= 0)
        {
            ChangesDiffHeader = path;
            ChangesDiffLines =
            [
                new DiffLine(DiffLineKind.Message, null, null, FormatBinarySize(info.Length)),
            ];
            return;
        }

        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var diffLines = new List<DiffLine>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i == lines.Length - 1 && lines[i].Length == 0)
            {
                continue;
            }

            diffLines.Add(lineKind == DiffLineKind.Added
                ? new DiffLine(DiffLineKind.Added, null, i + 1, lines[i])
                : new DiffLine(DiffLineKind.Context, null, null, lines[i]));
        }

        ChangesDiffLines = diffLines;
    }

    private void OnWorkingDiffLinePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectableDiffLine.IsSelected))
        {
            SelectedWorkingDiffLinesCount = WorkingDiffChangedLines.Count(line => line.IsSelected);
        }
    }

    private async Task<string> FormatWorkingBinaryMessageAsync(
        FileChangeItem change,
        DiffFile diffFile,
        CancellationToken cancellationToken)
    {
        long? size = null;
        var newPath = diffFile.NewPath.Length > 0 ? diffFile.NewPath : change.Path;
        var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? change.Path;
        if (change.IsStaged)
        {
            size = await TryReadBlobSizeAsync($":{newPath}", cancellationToken);
            if (size is null && diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"HEAD:{oldPath}", cancellationToken);
            }
        }
        else
        {
            var fullPath = ToFullPath(change.Path);
            if (File.Exists(fullPath))
            {
                size = new FileInfo(fullPath).Length;
            }
            else if (change.Status == 'D')
            {
                size = await TryReadBlobSizeAsync($":{oldPath}", cancellationToken);
            }
        }

        return FormatBinarySize(size);
    }

    private async Task<string> FormatCommitBinaryMessageAsync(
        string sha,
        string? comparisonFrom,
        string? comparisonTo,
        CommitFileItem file,
        DiffFile diffFile,
        CancellationToken cancellationToken)
    {
        long? size = null;
        var newPath = diffFile.NewPath.Length > 0 ? diffFile.NewPath : file.Path;
        var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? file.Path;
        if (comparisonFrom is not null && comparisonTo is not null)
        {
            if (!diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"{comparisonTo}:{newPath}", cancellationToken);
            }

            if (size is null)
            {
                size = await TryReadBlobSizeAsync($"{comparisonFrom}:{oldPath}", cancellationToken);
            }
        }
        else
        {
            if (!diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"{sha}:{newPath}", cancellationToken);
            }

            if (size is null)
            {
                size = await TryReadBlobSizeAsync($"{sha}^:{oldPath}", cancellationToken);
            }
        }

        return FormatBinarySize(size);
    }

    private static string FormatBinarySize(long? size) =>
        size is { } bytes ? $"Binary file, {bytes} bytes" : "Binary file";

    private async Task<long?> TryReadBlobSizeAsync(string objectName, CancellationToken cancellationToken)
    {
        var result = await Session.Runner.RunAsync(
            RepoPath,
            ["cat-file", "-s", objectName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        return long.TryParse(
            result.StandardOutput.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var size)
            ? size
            : null;
    }

    public async Task<IReadOnlyList<string>> GetLocalBranchNamesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
            return refs
                .Where(reference => reference.Kind == RefKind.LocalBranch)
                .Select(reference => reference.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<string>> GetTagNamesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
            return refs
                .Where(reference => reference.Kind == RefKind.Tag)
                .Select(reference => reference.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<RemoteItem>> GetRemotesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await Session.Runner.RunAsync(
                RepoPath,
                ["remote", "-v"],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rawLine in result.StandardOutput.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab < 0)
                {
                    continue;
                }

                var name = line[..tab];
                var rest = line[(tab + 1)..];
                const string fetchSuffix = "(fetch)";
                if (rest.EndsWith(fetchSuffix, StringComparison.Ordinal))
                {
                    map[name] = rest[..^fetchSuffix.Length].Trim();
                }
            }

            return map
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => new RemoteItem(pair.Key, pair.Value))
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<string?> ResolveRemoteAsync(
        string? preferredRemote = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await new RemoteOps(Session.Runner)
                .ResolveRemoteAsync(RepoPath, preferredRemote, Upstream, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<string>> ListRemoteHeadsAsync(
        string remote,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await new RemoteOps(Session.Runner).ListRemoteHeadsAsync(RepoPath, remote, cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<string>> GetCachedRemoteBranchNamesAsync(
        string remote,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
            var prefix = remote + "/";
            return refs
                .Where(reference => reference.Kind == RefKind.RemoteBranch
                    && reference.Name.StartsWith(prefix, StringComparison.Ordinal)
                    && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
                .Select(reference => reference.Name[prefix.Length..])
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public Task<string?> FetchAsync(FetchOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).FetchWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PullAsync(PullOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new RemoteOps(Session.Runner).PullWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token);
            await RefreshInfoAsync(token);
        }, cancellationToken);

    public Task<string?> PushAsync(PushOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PushWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> FetchAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).FetchAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PullAsync(PullStrategy strategy, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PullAsync(RepoPath, strategy, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PushAsync(
        Action<string>? onOutput = null,
        string? preferredRemote = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).PushAsync(
                RepoPath,
                BranchName,
                Upstream,
                onOutput,
                preferredRemote,
                cancellationToken: token),
            cancellationToken);

    public Task<string?> PushBranchAsync(
        string branchName,
        Action<string>? onOutput = null,
        string? preferredRemote = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).PushAsync(
                RepoPath,
                branchName,
                upstream: null,
                cancellationToken: token,
                onOutput: onOutput,
                preferredRemote: preferredRemote),
            cancellationToken);

    public Task<string?> MergeBranchAsync(string branchName, bool noFastForward = false, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new MergeOps(Session.Runner).MergeAsync(RepoPath, branchName, noFastForward, onOutput, cancellationToken: token);
            await RefreshInfoAsync(token);
        }, cancellationToken);

    public Task<string?> RebaseBranchAsync(string branchName, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new MergeOps(Session.Runner).RebaseAsync(RepoPath, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> FastForwardBranchAsync(
        string remote,
        string remoteBranch,
        string localBranch,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).FastForwardAsync(RepoPath, remote, remoteBranch, localBranch, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> TrackBranchAsync(
        string branchName,
        string upstream,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).TrackAsync(RepoPath, branchName, upstream, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> UntrackBranchAsync(
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).UntrackAsync(RepoPath, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> CreateTagAsync(
        string tagName,
        string? sha,
        string? message,
        string remote,
        bool pushToRemote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                var operations = new TagOps(Session.Runner);
                await operations.CreateAsync(RepoPath, tagName, sha, message, onOutput, cancellationToken: token);
                if (pushToRemote)
                {
                    await operations.PushAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token);
                }
            },
            cancellationToken);

    public Task<string?> PushTagAsync(
        string tagName,
        string remote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new TagOps(Session.Runner).PushAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> DeleteTagAsync(
        string tagName,
        bool alsoDeleteOnRemote,
        string remote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                var operations = new TagOps(Session.Runner);
                await operations.DeleteAsync(RepoPath, tagName, onOutput, cancellationToken: token);
                if (alsoDeleteOnRemote)
                {
                    await operations.DeleteRemoteAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token);
                }
            },
            cancellationToken);

    public Task<string?> DeleteBranchAsync(string branchName, bool force = false, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new BranchOps(Session.Runner).DeleteAsync(RepoPath, branchName, force, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> RenameBranchAsync(string oldName, string newName, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new BranchOps(Session.Runner).RenameAsync(RepoPath, oldName, newName, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> AbortOperationAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).AbortAsync(RepoPath, _repoState, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> ContinueOperationAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).ContinueAsync(RepoPath, _repoState, onOutput, cancellationToken: token), cancellationToken);

    public Task<bool> HasConflictMarkersAsync(string path, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).HasConflictMarkersAsync(RepoPath, path, cancellationToken);

    public Task<string?> ResolveConflictAsync(string path, string action, bool allowConflictMarkers = false, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token =>
        {
            var operations = new MergeOps(Session.Runner);
            return action switch
            {
                "ours" => operations.TakeOursAsync(RepoPath, path, token),
                "theirs" => operations.TakeTheirsAsync(RepoPath, path, token),
                _ => operations.MarkResolvedAsync(RepoPath, path, allowConflictMarkers, token),
            };
        }, cancellationToken);

    public Task<string?> CherryPickAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).CherryPickAsync(RepoPath, sha, token), cancellationToken);

    public Task<string?> RevertAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).RevertAsync(RepoPath, sha, token), cancellationToken);

    public Task<string?> ResetAsync(string sha, ResetMode mode, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).ResetWithBackupAsync(RepoPath, sha, mode, token), cancellationToken);

    public Task<string?> CheckoutRemoteAsLocalAsync(
        string localBranchName,
        string remoteBranchName,
        Action<string>? onOutput = null,
        bool track = true,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).CheckoutRemoteAsLocalAsync(RepoPath, localBranchName, remoteBranchName, track, token),
            cancellationToken);

    public Task<string?> DeleteRemoteBranchAsync(
        string remote,
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).DeleteBranchAsync(RepoPath, remote, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> CheckoutDetachedAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).CheckoutDetachedAsync(RepoPath, sha, token), cancellationToken);

    private async Task<string?> ExecuteAndRefreshAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await RunMutatingAsync(async token =>
            {
                await action(token);
                await RefreshInfoAsync(token);
            }, cancellationToken);
            if (_disposed)
            {
                return null;
            }

            _lastOwnHistoryReloadAt = Environment.TickCount64;
            CancelHistoryLoad();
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

    partial void OnSidebarFilterChanged(string value)
    {
        _sidebarFilterTimer.Stop();
        _sidebarFilterTimer.Start();
    }

    public async Task FocusBranchAsync(string branchName)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return;
        }

        var sha = _allBranches
            .FirstOrDefault(branch => string.Equals(branch.Name, branchName, StringComparison.Ordinal))
            ?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            try
            {
                var refs = await Session.ReadRefsAsync();
                sha = refs
                    .FirstOrDefault(reference => reference.Kind == RefKind.LocalBranch
                        && string.Equals(reference.Name, branchName, StringComparison.Ordinal))
                    ?.TargetSha;
            }
            catch (GitException)
            {
            }
        }

        if (!string.IsNullOrEmpty(sha))
        {
            await SelectCommitByShaAsync(sha);
        }
    }

    public void ScheduleSearch(string? rawQuery)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _searchCancellation);
        var query = rawQuery ?? string.Empty;
        var generation = ++_searchGeneration;
        if (string.IsNullOrWhiteSpace(query))
        {
            ClearSearch();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        var token = cancellation.Token;
        App.FireAndForget(
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await Dispatcher.UIThread.InvokeAsync(
                    () => App.FireAndForget(RunSearchAsync(query, generation, token), "Search"));
            }),
            "Search delay");
    }

    private void ClearSearch()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ClearSearch);
            return;
        }

        _activeSearchSource = null;
        IsSearchActive = false;
        IsFileSearch = false;
        HistoryItems = _historySource;
        if (_historySource is not null)
        {
            HistorySummary = _historySource.Count == 1 ? "1 commit" : $"{_historySource.Count:N0} commits";
            if (_hadSelectionBeforeSearch && _selectedBeforeSearch is not null)
            {
                var index = _historySource.IndexOfSha(_selectedBeforeSearch.Sha);
                if (index >= 0 && index < _historySource.Count)
                {
                    ResetCommitComparison();
                    SelectedCommit = _historySource[index] as HistoryRow;
                }
            }
        }

        _selectedBeforeSearch = null;
        _hadSelectionBeforeSearch = false;
        SearchStatusChanged?.Invoke(null);
    }

    private async Task RunSearchAsync(string rawQuery, int generation, CancellationToken token)
    {
        var source = _historySource;
        if (source is null)
        {
            return;
        }

        var query = SearchQuery.Parse(rawQuery);
        if (query.IsEmpty)
        {
            ClearSearch();
            return;
        }

        try
        {
            if (!IsSearchActive)
            {
                _selectedBeforeSearch = SelectedCommit;
                _hadSelectionBeforeSearch = SelectedCommit is not null;
            }

            IsSearchActive = true;
            var resultSource = new SearchResultsSource(source);
            _activeSearchSource = resultSource;
            HistoryItems = resultSource;
            ResetCommitComparison();
            SelectedCommit = null;
            HistorySummary = "Found 0";
            IsFileSearch = query.Field == SearchField.File;
            if (query.Field == SearchField.File)
            {
                await SearchFilesByPathIndexAsync(query, resultSource, source.Index, generation, token).ConfigureAwait(false);
                return;
            }

            var matches = await Task.Run(() => source.Index.SearchMetadata(query, token), token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                foreach (var index in matches)
                {
                    resultSource.AddIndex(index);
                }

                HistorySummary = $"Found {resultSource.Count}";
            });

            if (query.Field == SearchField.All && !string.IsNullOrWhiteSpace(query.Text))
            {
                await SearchBodiesAsync(query, resultSource, source.Index, generation, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (generation == _searchGeneration)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration)
                    {
                        SearchStatusChanged?.Invoke(null);
                    }
                });
            }
        }
    }

    private async Task SearchBodiesAsync(
        SearchQuery query,
        SearchResultsSource resultSource,
        HistoryIndex index,
        int generation,
        CancellationToken token)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (generation == _searchGeneration)
                {
                    SearchStatusChanged?.Invoke("Searching descriptions...");
                }
            });

            List<string> arguments =
            [
                "log",
                "--no-show-signature",
                "--encoding=UTF-8",
                .. AllRefsArguments,
                "-i",
                "--fixed-strings",
                $"--grep={query.Text}",
                "--format=%H",
            ];
            var batch = new List<int>();
            await foreach (var rawLine in Session.Runner.StreamAsync(
                               RepoPath,
                               arguments,
                               '\n',
                               new GitOptions { BackgroundRead = true },
                               token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var sha = rawLine.Trim();
                if (sha.Length != 40)
                {
                    continue;
                }

                var indexPosition = index.TryGetIndex(sha);
                if (indexPosition < 0)
                {
                    continue;
                }

                batch.Add(indexPosition);
                if (batch.Count < 100)
                {
                    continue;
                }

                var toAdd = batch;
                batch = [];
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        return;
                    }

                    foreach (var item in toAdd)
                    {
                        resultSource.AddIndex(item);
                    }

                    HistorySummary = $"Found {resultSource.Count}";
                });
            }

            if (batch.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        return;
                    }

                    foreach (var item in batch)
                    {
                        resultSource.AddIndex(item);
                    }

                    HistorySummary = $"Found {resultSource.Count}";
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
        }
    }

    private void StartPathIndexBuild()
    {
        if (_disposed || _pathIndexDisposed || _pathIndexCancellation?.IsCancellationRequested == true)
        {
            return;
        }

        _pathIndexBuildRequested = true;
        if (_pathIndexTask is { IsCompleted: false })
        {
            return;
        }

        _pathIndexCancellation ??= new CancellationTokenSource();
        var token = _pathIndexCancellation.Token;
        _pathIndexTask = Task.Run(() => RunPathIndexBuildLoopAsync(token));
    }

    private async Task RunPathIndexBuildLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() => _pathIndexBuildRequested = false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                await BuildPathIndexAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var repeat = await Dispatcher.UIThread.InvokeAsync(() => _pathIndexBuildRequested);
                if (!repeat)
                {
                    return;
                }
            }
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _pathIndexTask = null;
                if (!_pathIndexDisposed && !token.IsCancellationRequested && _pathIndexBuildRequested)
                {
                    StartPathIndexBuild();
                }
            });
        }
    }

    private async Task BuildPathIndexAsync(CancellationToken token)
    {
        var cachePath = PathIndexCache.GetCachePath(AppPaths.ForCurrentProcess().CacheDirectory, Session.CommonDir);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    SearchStatusChanged?.Invoke("File index: loading cache...");
                }
            });

            var index = _pathIndexCoordinator.GetOrLoad(Session.CommonDir, cachePath);
            _pathIndex = index;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _pathIndexReady.TrySetResult(index);
                if (!token.IsCancellationRequested
                    && SearchQuery.Parse(SearchText).Field == SearchField.File
                    && !string.IsNullOrWhiteSpace(SearchText))
                {
                    ScheduleSearch(SearchText);
                }
            });

            if (token.IsCancellationRequested)
            {
                return;
            }

            await _pathIndexCoordinator.BuildAsync(
                Session.CommonDir,
                Session.Runner,
                RepoPath,
                cachePath,
                (processed, total) =>
                {
                    var percent = total > 0 ? Math.Min(100, (int)(processed * 100L / total)) : 100;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            SearchStatusChanged?.Invoke($"File index: {percent}%");
                        }
                    });
                },
                token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _pathIndexReady.TrySetResult(_pathIndex);
                SearchStatusChanged?.Invoke(null);
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                SearchStatusChanged?.Invoke(null);
                if (SearchQuery.Parse(SearchText).Field == SearchField.File
                    && !string.IsNullOrWhiteSpace(SearchText))
                {
                    ScheduleSearch(SearchText);
                }
            });
        }
    }

    private async Task SearchFilesByPathIndexAsync(
        SearchQuery query,
        SearchResultsSource resultSource,
        HistoryIndex historyIndex,
        int generation,
        CancellationToken token)
    {
        try
        {
            var index = _pathIndex ?? await _pathIndexReady.Task.WaitAsync(token).ConfigureAwait(false);
            if (index is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration && ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        HistorySummary = "File index unavailable";
                    }
                });
                return;
            }

            var shas = await Task.Run(() => index.Search(query.Text, token), token).ConfigureAwait(false);
            var matches = new List<int>(shas.Count);
            foreach (var sha in shas)
            {
                var position = historyIndex.TryGetIndex(sha);
                if (position >= 0)
                {
                    matches.Add(position);
                }
            }

            var complete = index.IsComplete;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                foreach (var position in matches)
                {
                    resultSource.AddIndex(position);
                }

                HistorySummary = complete
                    ? $"Found {resultSource.Count}"
                    : $"Found {resultSource.Count} (incomplete)";
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task SearchFilesViaGitAsync()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(SearchFilesViaGitAsync);
            return;
        }

        var source = _historySource;
        var resultSource = _activeSearchSource;
        var query = SearchQuery.Parse(SearchText);
        if (source is null || resultSource is null || query.Field != SearchField.File || query.IsEmpty)
        {
            return;
        }

        var generation = _searchGeneration;
        var token = _searchCancellation?.Token ?? CancellationToken.None;
        try
        {
            SearchStatusChanged?.Invoke("Searching files via git...");
            List<string> arguments =
            [
                "log",
                "--no-show-signature",
                "--encoding=UTF-8",
                .. AllRefsArguments,
                "--format=%H",
                "--",
                $"*{query.Text}*",
            ];
            var batch = new List<int>();
            await foreach (var rawLine in Session.Runner.StreamAsync(
                               RepoPath,
                               arguments,
                               '\n',
                               new GitOptions
                               {
                                   BackgroundRead = true,
                                   AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
                               },
                               token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var sha = rawLine.Trim();
                if (sha.Length != 40)
                {
                    continue;
                }

                var position = source.Index.TryGetIndex(sha);
                if (position < 0)
                {
                    continue;
                }

                batch.Add(position);
                if (batch.Count < 100)
                {
                    continue;
                }

                var toAdd = batch;
                batch = [];
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        return;
                    }

                    foreach (var item in toAdd)
                    {
                        resultSource.AddIndex(item);
                    }

                    HistorySummary = $"Found {resultSource.Count}";
                });
            }

            if (batch.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        return;
                    }

                    foreach (var item in batch)
                    {
                        resultSource.AddIndex(item);
                    }

                    HistorySummary = $"Found {resultSource.Count}";
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (generation == _searchGeneration)
                {
                    SearchStatusChanged?.Invoke(null);
                }
            });
        }
    }

    public async Task SelectCommitByShaAsync(string sha)
    {
        if (string.IsNullOrEmpty(sha) || _historySource is null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(SearchText))
        {
            SearchText = string.Empty;
        }

        var index = _historySource.IndexOfSha(sha);
        if (index < 0 && !ShowAllBranches)
        {
            ShowAllBranches = true;
            await LoadHistoryAsync();
            index = _historySource?.IndexOfSha(sha) ?? -1;
        }

        if (index >= 0 && _historySource is not null && index < _historySource.Count)
        {
            SelectedCommit = _historySource[index] as HistoryRow;
        }
    }

    public void ToggleBranchGroup(string fullPath) => ToggleGroup(_collapsedBranchGroups, fullPath);

    public void ToggleRemoteGroup(string fullPath) => ToggleGroup(_collapsedRemoteGroups, fullPath);

    public void ToggleTagGroup(string fullPath) => ToggleGroup(_collapsedTagGroups, fullPath);

    private void ToggleGroup(HashSet<string> collapsedGroups, string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath) || !string.IsNullOrWhiteSpace(SidebarFilter))
        {
            return;
        }

        if (!collapsedGroups.Add(fullPath))
        {
            collapsedGroups.Remove(fullPath);
        }

        ApplySidebarFilter();
    }

    private void ApplySidebarFilter()
    {
        _sidebarFilterTimer.Stop();
        var filter = SidebarFilter.Trim();
        bool Matches(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var currentNames = _allBranches.Where(branch => branch.IsCurrent).Select(branch => branch.Name).ToHashSet(StringComparer.Ordinal);
        var branchByName = _allBranches.ToDictionary(branch => branch.Name, StringComparer.Ordinal);
        var branchTree = _allBranches.Count > 15;
        var filteredBranches = _allBranches.Where(branch => Matches(branch.Name)).ToList();
        var none = new HashSet<string>(StringComparer.Ordinal);
        var collapsedBranches = filter.Length == 0 ? _collapsedBranchGroups : none;
        var collapsedRemotes = filter.Length == 0 ? _collapsedRemoteGroups : none;
        var collapsedTags = filter.Length == 0 ? _collapsedTagGroups : none;

        var selectedSha = SelectedCommit?.Sha;
        var branchItems = new List<BranchItem>();
        foreach (var item in BuildTree(filteredBranches.Select(branch => branch.Name), branchTree, collapsedBranches))
        {
            if (item.Name.Length == 0)
            {
                var isExpanded = !collapsedBranches.Contains(item.GroupPath);
                var groupIsCurrent = !isExpanded
                    && currentNames.Any(name => name.StartsWith(item.GroupPath, StringComparison.Ordinal));
                branchItems.Add(new BranchItem(
                    string.Empty,
                    groupIsCurrent,
                    item.Label,
                    Depth: item.Depth,
                    FullPath: item.GroupPath,
                    IsExpanded: isExpanded));
            }
            else
            {
                var isCurrent = currentNames.Contains(item.Name);
                var worktreePath = _branchWorktrees.TryGetValue(item.Name, out var occupiedPath) ? occupiedPath : null;
                var branch = branchByName[item.Name];
                var sha = branch.Sha;
                var upstream = branch.Upstream;
                branchItems.Add(new BranchItem(
                    item.Name,
                    isCurrent,
                    item.Label,
                    worktreePath,
                    worktreePath is null ? null : $"Checked out in worktree: {worktreePath}",
                    sha,
                    item.Depth,
                    !string.IsNullOrEmpty(sha) && string.Equals(sha, selectedSha, StringComparison.OrdinalIgnoreCase),
                    upstream,
                    branch.Ahead,
                    branch.Behind));
            }
        }

        var filteredRemoteRefs = _allRemoteRefs.Where(pair => Matches(pair.Name)).ToList();
        var remoteShas = filteredRemoteRefs.ToDictionary(pair => pair.Name, pair => pair.Sha, StringComparer.Ordinal);
        var remoteItems = new List<SidebarRefItem>();
        foreach (var item in BuildTree(filteredRemoteRefs.Select(pair => pair.Name), forceTree: true, collapsedRemotes))
        {
            var sha = item.Name.Length == 0 ? string.Empty : remoteShas[item.Name];
            remoteItems.Add(new SidebarRefItem(
                item.Label,
                sha,
                item.Name,
                item.Depth,
                item.GroupPath,
                !collapsedRemotes.Contains(item.GroupPath)));
        }

        var filteredTags = _allTags.Where(pair => Matches(pair.Name)).ToList();
        var tagShas = filteredTags.ToDictionary(pair => pair.Name, pair => pair.Sha, StringComparer.Ordinal);
        var tagItems = new List<SidebarRefItem>();
        foreach (var item in BuildTree(filteredTags.Select(pair => pair.Name), forceTree: true, collapsedTags))
        {
            var sha = item.Name.Length == 0 ? string.Empty : tagShas[item.Name];
            tagItems.Add(new SidebarRefItem(
                item.Label,
                sha,
                item.Name,
                item.Depth,
                item.GroupPath,
                !collapsedTags.Contains(item.GroupPath)));
        }

        Branches = new ObservableCollection<BranchItem>(branchItems);
        RemoteBranches = new ObservableCollection<SidebarRefItem>(remoteItems);
        Tags = new ObservableCollection<SidebarRefItem>(tagItems);

        BranchesHeader = $"LOCAL BRANCHES ({filteredBranches.Count})";
        BranchesCount = filteredBranches.Count;
        RemotesHeader = $"REMOTES ({filteredRemoteRefs.Count})";
        RemotesCount = filteredRemoteRefs.Count;
        TagsHeader = $"TAGS ({filteredTags.Count})";
        TagsCount = filteredTags.Count;
        SidebarFilterApplied?.Invoke();
    }

    private static List<(string Label, string Name, int Depth, string GroupPath)> BuildTree(
        IEnumerable<string> names,
        bool forceTree,
        HashSet<string> collapsedGroups)
    {
        var list = names.ToList();
        if (!forceTree && list.Count <= 15)
        {
            return list.Select(name => (name, name, 0, string.Empty)).ToList();
        }

        var result = new List<(string Label, string Name, int Depth, string GroupPath)>();
        var seenFolders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in list)
        {
            var parts = name.Split('/');
            var prefix = string.Empty;
            var hidden = false;
            for (var depth = 0; depth < parts.Length - 1; depth++)
            {
                prefix = depth == 0 ? parts[depth] : prefix + "/" + parts[depth];
                var groupPath = prefix + "/";
                if (collapsedGroups.Contains(groupPath))
                {
                    hidden = true;
                }

                if (seenFolders.Add(prefix) && !hidden)
                {
                    result.Add((parts[depth] + "/", string.Empty, depth, groupPath));
                }
            }

            if (!hidden)
            {
                result.Add((parts[^1], name, parts.Length - 1, string.Empty));
            }
        }

        return result;
    }

    public void CancelHistoryLoad()
    {
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _detailsCancellation);
        CancelEligibilityCheck();
        CancelAndDispose(ref _fileDiffCancellation);
    }

    private void CancelEligibilityCheck()
    {
        _eligibilityCancellation?.Cancel();
        _eligibilityCancellation?.Dispose();
        _eligibilityCancellation = null;
    }

    private void ResetCommitComparison()
    {
        if (!IsComparingCommits && _comparisonFromSha is null && _comparisonToSha is null)
        {
            return;
        }

        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        CancelEligibilityCheck();
        _selectedRewriteEligibility = null;
        UpdateRewriteState();
        CommitFiles = [];
        CommitParents = [];
        _selectedCommitFiles = [];
        SelectedCommitFile = null;
        DiffLines = null;
        DiffHeader = "Select a file";
        CommitMeta = string.Empty;
        CommitBody = string.Empty;
        CommitSubject = "Select a commit";
    }

    public async Task ShowCommitComparisonAsync(HistoryRow older, HistoryRow newer)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        CancelEligibilityCheck();

        IsComparingCommits = true;
        _comparisonFromSha = older.Sha;
        _comparisonToSha = newer.Sha;
        _selectedRewriteEligibility = null;
        UpdateRewriteState();
        CommitFiles = [];
        CommitParents = [];
        _selectedCommitFiles = [];
        SelectedCommitFile = null;
        DiffLines = null;
        DiffHeader = "Select a file";
        CommitMeta = string.Empty;
        CommitBody = string.Empty;
        CommitSubject = $"Comparing {older.ShortSha} → {newer.ShortSha}";

        var cancellation = new CancellationTokenSource();
        _detailsCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var files = await Session.ReadComparisonFileChangesAsync(older.Sha, newer.Sha, token);
            token.ThrowIfCancellationRequested();
            var fileItems = files
                .Select(change => new CommitFileItem(
                    change.Path,
                    change.OldPath,
                    $"{StatusLetter(change.Status)}  {change.Path}",
                    change.Status))
                .ToList();
            CommitFiles = new ObservableCollection<CommitFileItem>(fileItems);

            if (fileItems.Count > 0)
            {
                SelectFirstCommitFile(fileItems[0]);
            }
            else
            {
                DiffHeader = "No file changes";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            if (!token.IsCancellationRequested)
            {
                DiffHeader = $"Failed to load comparison: {exception.Message}";
            }
        }
    }

    public Task ShowSingleCommitAsync(HistoryRow? row)
    {
        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        if (!ReferenceEquals(SelectedCommit, row))
        {
            var previous = SelectedCommit;
            SelectedCommit = row;
            if (!Equals(previous, row))
            {
                return Task.CompletedTask;
            }
        }

        return LoadCommitDetailsAsync(row);
    }

    private async Task LoadCommitDetailsAsync(HistoryRow? row)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        CancelEligibilityCheck();
        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        _selectedSha = row?.Sha;

        CommitFiles = [];
        CommitParents = [];
        _selectedCommitFiles = [];
        SelectedCommitFile = null;
        DiffLines = null;
        DiffHeader = "Select a file";

        if (row is null)
        {
            CommitSubject = "Select a commit";
            CommitMeta = string.Empty;
            CommitBody = string.Empty;
            _selectedRewriteEligibility = null;
            UpdateRewriteState();
            return;
        }

        CommitSubject = row.Subject;
        CommitMeta = $"{row.Author} · {row.Date}";
        CommitBody = string.Empty;
        _selectedRewriteEligibility = null;
        UpdateRewriteState();

        var eligibilityCancellation = new CancellationTokenSource();
        _eligibilityCancellation = eligibilityCancellation;
        _ = LoadEligibilityAsync(row, eligibilityCancellation, eligibilityCancellation.Token);

        var cancellation = new CancellationTokenSource();
        _detailsCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var bodyTask = Session.ReadBodyAsync(row.Sha, token);
            var filesTask = Session.ReadCommitFileChangesAsync(row.Sha, token);
            var parentsTask = Session.Runner.RunAsync(
                RepoPath,
                ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%P", row.Sha],
                new GitOptions { BackgroundRead = true },
                cancellationToken: token);
            var body = await bodyTask;
            var files = await filesTask;
            var parentsResult = await parentsTask;
            token.ThrowIfCancellationRequested();

            var parentItems = parentsResult.StandardOutput
                .Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(parentSha => new SidebarRefItem(parentSha[..Math.Min(7, parentSha.Length)], parentSha))
                .ToList();
            CommitParents = new ObservableCollection<SidebarRefItem>(parentItems);

            if (body.StartsWith(row.Subject, StringComparison.Ordinal))
            {
                body = body[row.Subject.Length..].TrimStart('\r', '\n');
            }

            CommitBody = body;
            var fileItems = files
                .Select(change => new CommitFileItem(
                    change.Path,
                    change.OldPath,
                    $"{StatusLetter(change.Status)}  {change.Path}",
                    change.Status))
                .ToList();
            CommitFiles = new ObservableCollection<CommitFileItem>(fileItems);

            if (fileItems.Count > 0)
            {
                SelectFirstCommitFile(fileItems[0]);
            }
            else
            {
                DiffHeader = "No file changes";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            DiffHeader = $"Failed to load commit: {exception.Message}";
        }
    }

    private async Task LoadEligibilityAsync(
        HistoryRow row,
        CancellationTokenSource cancellation,
        CancellationToken token)
    {
        try
        {
            await Task.Delay(EligibilityDebounceMs, token).ConfigureAwait(false);
            var eligibility = await CheckRewriteEligibilityAsync(row, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested
                    || !ReferenceEquals(_eligibilityCancellation, cancellation)
                    || !string.Equals(_selectedSha, row.Sha, StringComparison.Ordinal))
                {
                    return;
                }

                _selectedRewriteEligibility = eligibility;
                UpdateRewriteState();
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
        }
    }

    public async Task OpenFileHistoryAsync(string path)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);

        _fileHistoryPath = path;
        FileHistoryHeader = $"History: {path}";
        FileHistorySummary = "Loading...";
        FileHistoryDiffHeader = "Select a commit";
        FileHistoryDiffLines = null;
        FileHistoryEntries = [];
        SelectedFileHistoryEntry = null;
        IsFileHistoryView = true;

        var cancellation = new CancellationTokenSource();
        _fileHistoryCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var entries = new List<FileHistoryEntry>();
            await foreach (var item in new FileHistoryOps(Session.Runner)
                               .ReadHistoryAsync(RepoPath, path, token)
                               .ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var commit = item.Commit;
                var shortSha = commit.Sha.Length > 7 ? commit.Sha[..7] : commit.Sha;
                entries.Add(new FileHistoryEntry(
                    commit.Sha,
                    shortSha,
                    commit.Subject,
                    commit.AuthorName,
                    RelativeDateFormatter.Format(commit.AuthorDate, DateTimeOffset.Now),
                    commit.AuthorDate,
                    item.Path,
                    item.OldPath));
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || !IsFileHistoryView || !string.Equals(_fileHistoryPath, path, StringComparison.Ordinal))
                {
                    return;
                }

                FileHistoryEntries = new ObservableCollection<FileHistoryEntry>(entries);
                FileHistorySummary = entries.Count == 1 ? "1 commit" : $"{entries.Count:N0} commits";
                if (entries.Count > 0)
                {
                    SelectedFileHistoryEntry = entries[0];
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    FileHistorySummary = $"History unavailable: {exception.Message}";
                }
            });
        }
    }

    public async Task ShowFileHistorySelectionAsync(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileHistoryDiffCancellation);
        FileHistoryDiffLines = null;
        if (!IsFileHistoryView)
        {
            return;
        }

        if (selected.Count == 0)
        {
            FileHistoryDiffHeader = "Select a commit";
            return;
        }

        if (selected.Count > 2)
        {
            FileHistoryDiffHeader = "Select one commit for diff or two commits to compare";
            return;
        }

        var cancellation = new CancellationTokenSource();
        _fileHistoryDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var operations = new FileHistoryOps(Session.Runner);
            string header;
            IReadOnlyList<DiffFile> files;
            if (selected.Count == 1)
            {
                var entry = selected[0];
                header = $"{entry.ShortSha}  {entry.Subject}";
                files = await operations.ReadCommitDiffAsync(RepoPath, entry.Sha, entry.Path, entry.OldPath, token);
            }
            else
            {
                var ordered = selected
                    .OrderByDescending(entry => FileHistoryEntries.IndexOf(entry))
                    .ToList();
                header = $"{ordered[0].ShortSha} → {ordered[1].ShortSha}";
                var oldPath = string.Equals(ordered[0].Path, ordered[1].Path, StringComparison.Ordinal)
                    ? null
                    : ordered[0].Path;
                files = await operations.ReadComparisonDiffAsync(RepoPath, ordered[0].Sha, ordered[1].Sha, ordered[1].Path, oldPath, token);
            }

            token.ThrowIfCancellationRequested();
            var lines = new List<DiffLine>();
            var isBinary = false;
            foreach (var file in files)
            {
                if (file.IsBinary)
                {
                    isBinary = true;
                    break;
                }

                if (file.IsRenamed && file.Hunks.Count == 0)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {file.OldPath}. No content changes."));
                    continue;
                }

                foreach (var hunk in file.Hunks)
                {
                    lines.AddRange(hunk.Lines);
                }
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                if (isBinary)
                {
                    FileHistoryDiffHeader = $"{header} (binary file)";
                    FileHistoryDiffLines = [];
                    return;
                }

                FileHistoryDiffHeader = header;
                FileHistoryDiffLines = lines.Count > 0
                    ? lines
                    : [new DiffLine(DiffLineKind.Context, null, null, "No changes for this file.")];
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    FileHistoryDiffHeader = $"Failed to load diff: {exception.Message}";
                    FileHistoryDiffLines = [];
                }
            });
        }
    }

    public void CloseFileHistory()
    {
        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);
        FileHistoryEntries = [];
        SelectedFileHistoryEntry = null;
        FileHistoryDiffLines = null;
        FileHistoryDiffHeader = "Select a commit";
        IsFileHistoryView = false;
    }

    private void SelectFirstCommitFile(CommitFileItem first)
    {
        _selectedCommitFiles = [first];
        SelectedCommitFile = first;
        App.FireAndForget(LoadCommitFilesDiffAsync(_selectedCommitFiles), "Load file diff");
    }

    private async Task LoadCommitFilesDiffAsync(IReadOnlyList<CommitFileItem> files)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileDiffCancellation);

        DiffLines = null;
        var sha = _selectedSha;
        var comparisonFrom = IsComparingCommits ? _comparisonFromSha : null;
        var comparisonTo = IsComparingCommits ? _comparisonToSha : null;
        if (files.Count == 0 || (sha is null && (comparisonFrom is null || comparisonTo is null)))
        {
            DiffHeader = "Select a file";
            return;
        }

        if (files.Count == 1)
        {
            await LoadSingleCommitFileDiffAsync(files[0], sha, comparisonFrom, comparisonTo);
            return;
        }

        DiffHeader = $"{files.Count} files selected";
        var cancellation = new CancellationTokenSource();
        _fileDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var paths = new List<string>();
            foreach (var file in files)
            {
                if (!string.IsNullOrEmpty(file.OldPath)
                    && !string.Equals(file.OldPath, file.Path, StringComparison.Ordinal)
                    && !paths.Contains(file.OldPath, StringComparer.Ordinal))
                {
                    paths.Add(file.OldPath);
                }

                if (!paths.Contains(file.Path, StringComparer.Ordinal))
                {
                    paths.Add(file.Path);
                }
            }

            var diffFiles = comparisonFrom is not null && comparisonTo is not null
                ? await Session.ReadComparisonDiffAsync(comparisonFrom, comparisonTo, paths, token)
                : await Session.ReadCommitDiffAsync(sha!, paths, token);
            token.ThrowIfCancellationRequested();
            var lines = new List<DiffLine>();
            var totalLines = 0;
            var notShown = 0;
            for (var i = 0; i < files.Count; i++)
            {
                if (i >= MultiFileMaxFiles || totalLines >= MultiFileMaxLines)
                {
                    notShown = files.Count - i;
                    break;
                }

                var file = files[i];
                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, file.DisplayPath));
                totalLines++;
                var diffFile = diffFiles.FirstOrDefault(candidate =>
                    string.Equals(candidate.NewPath, file.Path, StringComparison.Ordinal)
                    || string.Equals(candidate.OldPath, file.Path, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(file.OldPath)
                        && (string.Equals(candidate.NewPath, file.OldPath, StringComparison.Ordinal)
                            || string.Equals(candidate.OldPath, file.OldPath, StringComparison.Ordinal))));
                var fileLines = new List<DiffLine>();
                if (diffFile is null)
                {
                    fileLines.Add(new DiffLine(DiffLineKind.Context, null, null, "No diff"));
                }
                else if (diffFile.IsBinary)
                {
                    fileLines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                }
                else if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
                {
                    var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? string.Empty;
                    fileLines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {oldPath}. No content changes."));
                }
                else
                {
                    foreach (var hunk in diffFile.Hunks)
                    {
                        fileLines.AddRange(hunk.Lines);
                    }
                }

                var available = MultiFileMaxLines - totalLines;
                if (fileLines.Count > available)
                {
                    lines.AddRange(fileLines.Take(available));
                    totalLines = MultiFileMaxLines;
                    notShown = files.Count - i - 1;
                    break;
                }

                lines.AddRange(fileLines);
                totalLines += fileLines.Count;
            }

            if (notShown > 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, $"\u2026 {notShown} more files not shown"));
            }

            DiffLines = lines;
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            DiffHeader = $"Failed to load diff: {exception.Message}";
            DiffLines = [];
        }
    }

    private async Task LoadSingleCommitFileDiffAsync(
        CommitFileItem file,
        string? sha,
        string? comparisonFrom,
        string? comparisonTo)
    {
        DiffHeader = file.DisplayPath;
        var cancellation = new CancellationTokenSource();
        _fileDiffCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var files = comparisonFrom is not null && comparisonTo is not null
                ? await Session.ReadComparisonDiffAsync(comparisonFrom, comparisonTo, file.Path, file.OldPath, token)
                : await Session.ReadCommitDiffAsync(sha!, file.Path, file.OldPath, token);
            token.ThrowIfCancellationRequested();

            var diffFile = files.FirstOrDefault();
            if (diffFile is null)
            {
                DiffHeader = $"{file.DisplayPath} (no diff)";
                DiffLines = [];
                return;
            }

            if (diffFile.IsBinary)
            {
                DiffHeader = file.DisplayPath;
                DiffLines =
                [
                    new DiffLine(
                        DiffLineKind.Message,
                        null,
                        null,
                        await FormatCommitBinaryMessageAsync(
                            sha ?? string.Empty,
                            comparisonFrom,
                            comparisonTo,
                            file,
                            diffFile,
                            token)),
                ];
                return;
            }

            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? string.Empty;
                DiffHeader = file.DisplayPath;
                DiffLines =
                [
                    new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {oldPath}. No content changes."),
                ];
                return;
            }

            var lines = new List<DiffLine>();
            foreach (var hunk in diffFile.Hunks)
            {
                lines.AddRange(hunk.Lines);
            }

            DiffLines = lines;
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            DiffHeader = $"Failed to load diff: {exception.Message}";
            DiffLines = [];
        }
    }

    private async Task<HeadInfo?> TryReadHeadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadHeadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
        }
    }

    private async Task<IReadOnlySet<string>> TryReadUnpushedAsync(CancellationToken cancellationToken)
    {
        try
        {
            var remotes = await Session.Runner.RunAsync(
                RepoPath,
                ["remote"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (remotes.ExitCode != 0 || string.IsNullOrWhiteSpace(remotes.StandardOutput))
            {
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            var result = await Session.Runner.RunAsync(
                RepoPath,
                ["rev-list", "HEAD", "--not", "--remotes"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            return result.StandardOutput
                .Split(['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (GitException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<IReadOnlyList<RefInfo>> TryReadRefsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return [];
        }
    }

    private static int MaxLaneOf(GraphRow row)
    {
        var max = row.Lane;
        for (var i = 0; i < row.ActiveLanes.Count; i++)
        {
            if (row.ActiveLanes[i] > max)
            {
                max = row.ActiveLanes[i];
            }
        }

        return max;
    }

    private static readonly string[] AllRefsArguments = ["--ignore-missing", "--branches", "--remotes", "--tags", "HEAD"];

    private static IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> BuildRefLabels(
        IReadOnlyList<RefInfo> refs,
        HeadInfo? head,
        IReadOnlyList<WorktreeInfo> worktrees,
        string currentRepoPath,
        IReadOnlyDictionary<string, string> worktreeAgents)
    {
        var map = new Dictionary<string, List<RefBadge>>(StringComparer.OrdinalIgnoreCase);

        void Add(string sha, RefBadge badge)
        {
            if (!map.TryGetValue(sha, out var list))
            {
                list = [];
                map[sha] = list;
            }

            if (!list.Contains(badge))
            {
                list.Add(badge);
            }
        }

        var currentBranch = head is { IsDetached: false } ? head.Branch : null;

        foreach (var reference in refs)
        {
            if (reference.Kind == RefKind.LocalBranch)
            {
                if (reference.IsCurrent || string.Equals(reference.Name, currentBranch, StringComparison.Ordinal))
                {
                    Add(reference.TargetSha, new RefBadge($"HEAD → {reference.Name}", RefBadgeKind.Head));
                }
                else
                {
                    Add(reference.TargetSha, new RefBadge(reference.Name, RefBadgeKind.LocalBranch));
                }
            }
            else if (reference.Kind == RefKind.RemoteBranch)
            {
                if (reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
                {
                    continue;
                }

                Add(reference.TargetSha, new RefBadge(reference.Name, RefBadgeKind.RemoteBranch));
            }
            else if (reference.Kind == RefKind.Tag)
            {
                Add(reference.TargetSha, new RefBadge(reference.Name, RefBadgeKind.Tag));
            }
        }

        foreach (var worktree in worktrees)
        {
            if (string.IsNullOrEmpty(worktree.HeadSha) || PathsEqual(worktree.Path, currentRepoPath))
            {
                continue;
            }

            var label = worktreeAgents.TryGetValue(NormalizePath(worktree.Path), out var agent) && !string.IsNullOrWhiteSpace(agent)
                ? agent
                : FolderName(worktree.Path);
            Add(worktree.HeadSha, new RefBadge($"wt · {label}", RefBadgeKind.Worktree));
        }

        var currentUpstream = refs
            .FirstOrDefault(reference => reference.Kind == RefKind.LocalBranch
                && (reference.IsCurrent || string.Equals(reference.Name, currentBranch, StringComparison.Ordinal)))
            ?.Upstream;
        int LabelPriority(RefBadge badge)
        {
            if (badge.Kind == RefBadgeKind.Head)
            {
                return 0;
            }

            if (badge.Kind == RefBadgeKind.RemoteBranch
                && !string.IsNullOrEmpty(currentUpstream)
                && string.Equals(badge.Text, currentUpstream, StringComparison.Ordinal))
            {
                return 1;
            }

            if (badge.Kind == RefBadgeKind.LocalBranch
                && (string.Equals(badge.Text, "main", StringComparison.Ordinal)
                    || string.Equals(badge.Text, "master", StringComparison.Ordinal)))
            {
                return 2;
            }

            if (badge.Kind == RefBadgeKind.Tag)
            {
                return 3;
            }

            return badge.Kind switch
            {
                RefBadgeKind.LocalBranch => 4,
                RefBadgeKind.RemoteBranch => 5,
                RefBadgeKind.Worktree => 6,
                _ => 7,
            };
        }

        const int maxVisibleLabels = 3;
        var result = new Dictionary<string, IReadOnlyList<RefBadge>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map)
        {
            var badges = pair.Value
                .OrderBy(LabelPriority)
                .ThenBy(badge => badge.Text, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (badges.Length <= maxVisibleLabels)
            {
                result[pair.Key] = badges;
                continue;
            }

            var visible = new RefBadge[maxVisibleLabels + 1];
            Array.Copy(badges, visible, maxVisibleLabels);
            var hiddenToolTip = string.Join("\n", badges.Skip(maxVisibleLabels).Select(badge => badge.Text));
            visible[maxVisibleLabels] = new RefBadge(
                $"+{badges.Length - maxVisibleLabels}",
                RefBadgeKind.Overflow,
                hiddenToolTip);
            result[pair.Key] = visible;
        }

        return result;
    }

    private static char StatusLetter(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => 'A',
        FileChangeStatus.Deleted => 'D',
        FileChangeStatus.Renamed => 'R',
        FileChangeStatus.Copied => 'C',
        FileChangeStatus.TypeChanged => 'T',
        FileChangeStatus.Unmerged => 'U',
        FileChangeStatus.Untracked => '?',
        _ => 'M',
    };
}
