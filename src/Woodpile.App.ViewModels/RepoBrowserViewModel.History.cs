using System.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private FileHistoryViewModel? _history;
    private BrowserReference? _historyReference;
    private PathHistoryQuery? _historyQuery;
    private FileHistoryRestoreState? _pendingHistoryRestore;
    private bool _historyTransactionActive;
    private int _historyTransactionGeneration;
    private HistoryRestoreRequest? _activeRefreshRestore;
    private long _historyContextVersion;
    private bool _historyFirstParent;
    private PendingBlamePin? _pendingBlamePin;

    public FileHistoryViewModel? History => _history;

    public string HistoryFolderNotice =>
        !_disposed && !_isRootSelected && _selectedRow is { IsFolder: true }
            ? "Includes changes in subfolders. History of a folder does not follow renames."
            : string.Empty;

    public bool HasHistoryFolderNotice => HistoryFolderNotice.Length > 0;

    public string HistoryEmptyMessage
    {
        get
        {
            if (_disposed
                || _history is not { } history
                || !history.HasReachedEnd
                || history.IsLoading
                || history.CanRetry
                || history.Entries.Count != 0)
            {
                return string.Empty;
            }

            if (_isRootSelected)
            {
                return "No commits in this repository.";
            }

            return _selectedRow is { IsFolder: true }
                ? $"No commits changed this folder on {RefText}."
                : $"No commits changed this file on {RefText}.";
        }
    }

    public bool HasHistoryEmptyMessage => HistoryEmptyMessage.Length > 0;

    /// <summary>
    /// Captures the request for a history commit in another Browse files window on the same tree node.
    /// A node that is missing at that commit follows the nearest-ancestor rule and shows its banner.
    /// </summary>
    public BrowserOpenRequest? CaptureHistoryEntryRequest(FileHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_disposed || entry.Sha.Length == 0 || !IsAvailable || CommitSha.Length == 0)
        {
            return null;
        }

        var path = SelectedPath ?? string.Empty;
        var kind = SelectedPath is null ? TreeEntryKind.Tree : SelectedKind ?? TreeEntryKind.Tree;
        return new BrowserOpenRequest(
            BrowserReference.Snapshot(entry.Sha), path, kind, BrowserDetailMode.History);
    }

    public Task OpenHistoryEntryInNewWindowAsync(FileHistoryEntry entry) =>
        CaptureHistoryEntryRequest(entry) is { } request ? OpenInNewWindowAsync(request) : Task.CompletedTask;

    public Task OpenInNewWindowAsync(BrowserOpenRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        _openRequest(request);
        return Task.CompletedTask;
    }

    private void NotifyHistoryDisplayChanged()
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(HistoryFolderNotice));
        OnPropertyChanged(nameof(HasHistoryFolderNotice));
        OnPropertyChanged(nameof(HistoryEmptyMessage));
        OnPropertyChanged(nameof(HasHistoryEmptyMessage));
    }

    public bool HistoryFirstParent
    {
        get => _historyFirstParent;
        set
        {
            if (_disposed || _historyFirstParent == value)
            {
                return;
            }

            _historyFirstParent = value;
            OnPropertyChanged(nameof(HistoryFirstParent));
            _dependencies?.SaveHistoryFirstParent?.Invoke(value);
            OnHistoryFirstParentChanged();
        }
    }

    // For the window tests of the shell: the history is created on the first entry only.
    private FileHistoryViewModel? EnsureHistory()
    {
        if (_history is not null || _dependencies is null || _disposed)
        {
            return _history;
        }

        var history = new FileHistoryViewModel(
            _session,
            _dependencies.Ui,
            _dependencies.Syntax,
            fileLog: null,
            isCovered: () => _disposed || !IsHistoryMode,
            historySource: _historySource,
            batchDelay: null,
            clock: null,
            commitDiff: _commitDiff,
            comparisonDiff: _comparisonDiff,
            describeError: _describeError);
        history.Whitespace = Diff.Whitespace;
        history.PropertyChanged += OnHistoryPropertyChanged;
        history.Entries.CollectionChanged += OnHistoryEntriesChanged;
        _dependencies.Diff.PropertyChanged += OnDiffSettingsChanged;
        _history = history;
        OnPropertyChanged(nameof(History));
        NotifyHistoryDisplayChanged();
        return history;
    }

    private void OnDiffSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || _history is not { } history)
        {
            return;
        }

        if (e.PropertyName is nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges)
            or nameof(DiffDisplayViewModel.IgnoreLineEndingChanges))
        {
            history.Whitespace = Diff.Whitespace;
        }
    }

    private void ReleaseHistory()
    {
        _pendingBlamePin = null;
        _pendingHistoryRestore = null;
        _historyQuery = null;
        _historyReference = null;
        _historyTransactionActive = false;
        ResetHistoryOptimizeOnRelease();
        var history = _history;
        _history = null;
        if (history is null)
        {
            return;
        }

        history.PropertyChanged -= OnHistoryPropertyChanged;
        history.Entries.CollectionChanged -= OnHistoryEntriesChanged;
        _dependencies?.Diff.PropertyChanged -= OnDiffSettingsChanged;
        history.Dispose();
        OnPropertyChanged(nameof(History));
        NotifyHistoryDisplayChanged();
    }

    private PathHistoryQuery? BuildHistoryQuery()
    {
        if (!_isAvailable || _commitSha.Length == 0)
        {
            return null;
        }

        if (_isRootSelected)
        {
            return new PathHistoryQuery(_commitSha, string.Empty, IsFolder: true, Follow: false, FirstParent: _historyFirstParent);
        }

        if (_selectedRow is not { } row)
        {
            return null;
        }

        return row.Kind == TreeEntryKind.Tree
            ? new PathHistoryQuery(_commitSha, row.Path, IsFolder: true, Follow: false, FirstParent: _historyFirstParent)
            : new PathHistoryQuery(_commitSha, row.Path, IsFolder: false, Follow: true, FirstParent: _historyFirstParent, IsSubmodule: row.IsSubmodule);
    }

    private TreeEntryKind CurrentNodeKind() =>
        _isRootSelected ? TreeEntryKind.Tree : _selectedRow?.Kind ?? TreeEntryKind.Tree;

    private HistoryRestoreRequest? CaptureHistoryRestoreRequest()
    {
        if (_history is not { } history)
        {
            return null;
        }

        var currentQuery = BuildHistoryQuery();
        if (currentQuery is null)
        {
            return null;
        }

        if (_activeRefreshRestore is { } active
            && active.ContextVersion == _historyContextVersion
            && SameNode(active, currentQuery))
        {
            return active;
        }

        if (_historyQuery is not { } query
            || _historyReference != _published
            || query != currentQuery)
        {
            return null;
        }

        return new HistoryRestoreRequest(
            history.CaptureRestoreState(),
            query.Path,
            query.IsFolder,
            query.FirstParent,
            CurrentNodeKind(),
            _historyContextVersion);
    }

    private void BeginHistoryTransaction(
        RepoBrowserHistoryChange reason,
        int generation,
        HistoryRestoreRequest? restore)
    {
        if (reason is not (RepoBrowserHistoryChange.Refresh or RepoBrowserHistoryChange.ContextChanged))
        {
            _activeRefreshRestore = null;
            return;
        }

        _historyTransactionActive = true;
        _historyTransactionGeneration = generation;
        _activeRefreshRestore = reason == RepoBrowserHistoryChange.Refresh ? restore : null;
        if (_history is not { } history)
        {
            return;
        }

        if (reason == RepoBrowserHistoryChange.ContextChanged)
        {
            EndHistoryOptimizeRun();
            history.ResetContext();
            _historyQuery = null;
            _historyReference = null;
            _pendingHistoryRestore = null;
        }
        else
        {
            EndHistoryOptimizeRun();
            history.Suspend();
        }
    }

    private void FinishHistoryTransaction(int generation)
    {
        if (_historyTransactionGeneration == generation)
        {
            _historyTransactionActive = false;
            _activeRefreshRestore = null;
        }
    }

    private void RestoreHistoryAfterCancelledRefresh()
    {
        if (_disposed || _detailMode != BrowserDetailMode.History)
        {
            return;
        }

        var query = BuildHistoryQuery();
        if (query is null)
        {
            return;
        }

        if (_dependencies is null)
        {
            return;
        }

        var history = EnsureHistory();
        if (history is null)
        {
            return;
        }

        if (TryApplyPendingBlamePin(history, query))
        {
            return;
        }

        if (history.IsSuspended
            && _historyQuery is not null
            && _historyReference == _published
            && SameNodeOfQuery(_historyQuery, query))
        {
            if (history.HasReachedEnd && !history.IsLoading && !history.CanRetry)
            {
                ObserveHistory(history.ResumeAsync());
                return;
            }

            var restore = history.CaptureRestoreState();
            _pendingHistoryRestore = null;
            _historyQuery = query;
            StartHistoryRefresh(history, query, restore);
            return;
        }

        OpenHistoryFresh(history, query);
    }

    private void UpdateHistory(RepoBrowserHistoryChange reason, HistoryRestoreRequest? restore)
    {
        if (_disposed)
        {
            return;
        }

        if (reason == RepoBrowserHistoryChange.ContextChanged)
        {
            _pendingBlamePin = null;
            _historyContextVersion++;
            if (_historyTransactionActive)
            {
                ResetHistoryContext();
                return;
            }
        }

        if (_detailMode != BrowserDetailMode.History)
        {
            EndHistoryOptimizeRun();
            if (reason == RepoBrowserHistoryChange.ModeChanged)
            {
                if (_history is { IsSuspended: false } history)
                {
                    history.Suspend();
                }

                return;
            }

            if (reason == RepoBrowserHistoryChange.Refresh
                && _history is not null
                && _historyQuery is not null
                && _historyReference == _published
                && restore is not null
                && RestoreMatches(restore, BuildHistoryQuery()))
            {
                _pendingHistoryRestore = restore.Restore;
                _historyQuery = BuildHistoryQuery();
                _historyReference = _published;
                return;
            }

            ResetHiddenHistoryContext();
            return;
        }

        var query = BuildHistoryQuery();
        if (query is null)
        {
            ResetHistoryContext();
            return;
        }

        if (_historyTransactionActive)
        {
            return;
        }

        if (_dependencies is null)
        {
            return;
        }

        var historyModel = EnsureHistory();
        if (historyModel is null)
        {
            return;
        }

        if (TryApplyPendingBlamePin(historyModel, query))
        {
            return;
        }

        if (reason == RepoBrowserHistoryChange.Refresh)
        {
            var pending = _pendingHistoryRestore;
            var restoreMatches = restore is not null && RestoreMatches(restore, query);
            var restoreState = restoreMatches ? restore!.Restore : pending;
            if (_historyQuery is not null
                && _historyReference == _published
                && (restore is null ? SameNodeOfQuery(_historyQuery, query) : restoreMatches))
            {
                _pendingHistoryRestore = null;
                _historyQuery = query;
                _historyReference = _published;
                if (restoreState is not null)
                {
                    StartHistoryRefresh(historyModel, query, restoreState);
                    return;
                }
            }

            OpenHistoryFresh(historyModel, query);
            return;
        }

        if (reason == RepoBrowserHistoryChange.ModeChanged)
        {
            if (_pendingHistoryRestore is { } pending
                && _historyQuery is not null
                && _historyReference == _published
                && SameNodeOfQuery(_historyQuery, query))
            {
                _pendingHistoryRestore = null;
                _historyQuery = query;
                _historyReference = _published;
                StartHistoryRefresh(historyModel, query, pending);
                return;
            }

            if (_historyQuery is not null
                && _historyReference == _published
                && SameNodeOfQuery(_historyQuery, query))
            {
                if (historyModel.IsSuspended)
                {
                    _historyQuery = query;
                    _historyReference = _published;
                    if (historyModel.HasReachedEnd && !historyModel.IsLoading && !historyModel.CanRetry)
                    {
                        ObserveHistory(historyModel.ResumeAsync());
                    }
                    else
                    {
                        var restoreState = historyModel.CaptureRestoreState();
                        StartHistoryRefresh(historyModel, query, restoreState);
                    }
                }

                return;
            }

            OpenHistoryFresh(historyModel, query);
            return;
        }

        // Initial and ContextChanged use a fresh history stream (auto-select is allowed once).
        if (reason == RepoBrowserHistoryChange.Initial
            && _historyQuery is not null
            && _historyReference == _published
            && SameNodeOfQuery(_historyQuery, query)
            && historyModel.IsSuspended)
        {
            if (historyModel.HasReachedEnd && !historyModel.IsLoading && !historyModel.CanRetry)
            {
                ObserveHistory(historyModel.ResumeAsync());
            }
            else
            {
                StartHistoryRefresh(historyModel, query, historyModel.CaptureRestoreState());
            }

            return;
        }

        OpenHistoryFresh(historyModel, query);
    }

    private void OpenHistoryFresh(FileHistoryViewModel history, PathHistoryQuery query)
    {
        _pendingHistoryRestore = null;
        _historyQuery = query;
        _historyReference = _published;
        BeginHistoryOptimizeRun();
        var task = history.OpenAsync(query);
        SyncHistoryOptimizeState();
        ObserveHistory(task);
    }

    private void StartHistoryRefresh(FileHistoryViewModel history, PathHistoryQuery query, FileHistoryRestoreState? restore)
    {
        BeginHistoryOptimizeRun();
        var task = history.RefreshAsync(query, restore);
        SyncHistoryOptimizeState();
        ObserveHistory(task);
    }

    private void ResetHiddenHistoryContext()
    {
        EndHistoryOptimizeRun();
        _pendingBlamePin = null;
        _pendingHistoryRestore = null;
        _historyQuery = null;
        _historyReference = null;
        _history?.ResetContext();
    }

    private void ResetHistoryContext()
    {
        EndHistoryOptimizeRun();
        _pendingBlamePin = null;
        _pendingHistoryRestore = null;
        _historyQuery = null;
        _historyReference = null;
        _history?.ResetContext();
    }

    private void OnBlameShowCommitRequested(object? sender, BlameCommit commit)
    {
        if (_disposed || _detailMode != BrowserDetailMode.Blame)
        {
            return;
        }

        var selection = CurrentSelection;
        if (selection is null
            || selection.Path.Length == 0
            || _commitSha.Length == 0
            || commit.IsUncommitted
            || commit.Sha.Length == 0)
        {
            return;
        }

        var query = new PathHistoryQuery(_commitSha, selection.Path, IsFolder: false, Follow: true, FirstParent: _historyFirstParent);
        FileHistoryRestoreState? previous = null;
        if (_history is { } history)
        {
            previous = _historyQuery == query && _historyReference == _published
                ? history.CaptureRestoreState()
                : history.CaptureEmptyRestoreState();
        }

        _pendingBlamePin = new PendingBlamePin(
            _generation,
            _published,
            selection,
            query,
            commit,
            previous,
            _lifetime.Token);
        DetailMode = BrowserDetailMode.History;
        if (_detailMode == BrowserDetailMode.History && _pendingBlamePin is not null && !_historyTransactionActive)
        {
            ApplyPendingBlamePinIfPossible();
        }
    }

    private void ApplyPendingBlamePinIfPossible()
    {
        if (_disposed || _detailMode != BrowserDetailMode.History || _pendingBlamePin is null || _dependencies is null)
        {
            return;
        }

        var query = BuildHistoryQuery();
        if (query is null)
        {
            _pendingBlamePin = null;
            return;
        }

        var history = EnsureHistory();
        if (history is not null)
        {
            TryApplyPendingBlamePin(history, query);
        }
    }

    private bool TryApplyPendingBlamePin(FileHistoryViewModel history, PathHistoryQuery query)
    {
        if (_pendingBlamePin is not { } pin)
        {
            return false;
        }

        _pendingBlamePin = null;
        if (!IsPendingBlamePinCurrent(pin, query))
        {
            return false;
        }

        _pendingHistoryRestore = null;
        _historyQuery = query;
        _historyReference = _published;
        BeginHistoryOptimizeRun();
        var task = history.ShowBlameCommitAsync(query, pin.Commit, pin.Previous, pin.Token);
        SyncHistoryOptimizeState();
        ObserveHistory(task);
        return true;
    }

    private bool IsPendingBlamePinCurrent(PendingBlamePin pin, PathHistoryQuery query) =>
        !_disposed
        && _detailMode == BrowserDetailMode.History
        && !pin.Token.IsCancellationRequested
        && pin.Generation == _generation
        && pin.Reference == _published
        && string.Equals(pin.Selection.CommitSha, _commitSha, StringComparison.Ordinal)
        && pin.Query == query
        && string.Equals(pin.Selection.Path, SelectedPath, StringComparison.Ordinal)
        && pin.Selection.Kind == CurrentNodeKind();

    private void OnHistoryFirstParentChanged()
    {
        _historyContextVersion++;
        _activeRefreshRestore = null;
        ResetHistoryContext();
        if (_disposed || _detailMode != BrowserDetailMode.History || _historyTransactionActive || _dependencies is null)
        {
            return;
        }

        var query = BuildHistoryQuery();
        if (query is null)
        {
            return;
        }

        var history = EnsureHistory();
        if (history is not null)
        {
            OpenHistoryFresh(history, query);
        }
    }

    private void ObserveHistory(Task task) => _observeChild(task);

    private bool SameNode(HistoryRestoreRequest restore, PathHistoryQuery? query) =>
        query is not null
        && string.Equals(restore.Path, query.Path, StringComparison.Ordinal)
        && restore.IsFolder == query.IsFolder
        && restore.FirstParent == query.FirstParent
        && restore.NodeKind == CurrentNodeKind();

    private bool RestoreMatches(HistoryRestoreRequest restore, PathHistoryQuery? query) =>
        restore.ContextVersion == _historyContextVersion && SameNode(restore, query);

    private static bool SameNodeOfQuery(PathHistoryQuery left, PathHistoryQuery right) =>
        string.Equals(left.Path, right.Path, StringComparison.Ordinal)
        && left.IsFolder == right.IsFolder
        && left.Follow == right.Follow
        && left.FirstParent == right.FirstParent;

    private sealed record HistoryRestoreRequest(
        FileHistoryRestoreState Restore,
        string Path,
        bool IsFolder,
        bool FirstParent,
        TreeEntryKind NodeKind,
        long ContextVersion);

    private sealed record PendingBlamePin(
        int Generation,
        BrowserReference Reference,
        BrowserSelectionSnapshot Selection,
        PathHistoryQuery Query,
        BlameCommit Commit,
        FileHistoryRestoreState? Previous,
        CancellationToken Token);
}
