using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

public sealed partial class FileHistoryViewModel
{
    private static readonly IReadOnlyList<FileHistoryEntry> EmptySelection =
        Array.AsReadOnly(Array.Empty<FileHistoryEntry>());

    private IReadOnlyList<FileHistoryEntry> _selectedEntries = EmptySelection;
    private PendingRestore? _pendingRestore;
    private CancellationTokenSource? _diffCancellation;
    private StaleContentTimer? _staleDiff;
    private DiffWhitespace _whitespace;
    private PathHistoryQuery? _currentQuery;
    private bool _legacyFormat;
    private bool _suspended;
    private bool _publishingSelection;
    private bool _autoSelecting;
    private bool _autoDiffStarted;
    private bool _diffNeedsReload;
    private int _selectionIntentVersion;
    private int _scrollIntentVersion;
    private long _contextVersion;
    private long _diffVersion;
    private long _staleOwnerVersion;

    [ObservableProperty]
    private string? _selectionNotice;

    internal Func<FileHistoryPlace?>? FirstVisibleEntry { get; set; }

    internal event EventHandler<FileHistoryScrollRestore>? ScrollRestoreRequested;

    internal bool HasPendingAutoSelectionDiff { get; private set; }

    internal Task LoadPendingAutoSelectionDiffAsync()
    {
        if (_disposed || !HasPendingAutoSelectionDiff)
        {
            return Task.CompletedTask;
        }

        HasPendingAutoSelectionDiff = false;
        var selected = _selectedEntries;
        return selected.Count is 1 or 2 ? UpdateDiffForSelectionAsync(selected) : Task.CompletedTask;
    }

    public IReadOnlyList<FileHistoryEntry> SelectedEntries => _selectedEntries;

    public string SelectionSummary =>
        _selectedEntries.Count == 2
            ? $"2 selected: {_selectedEntries[1].ShortSha} \u2192 {_selectedEntries[0].ShortSha}"
            : string.Empty;

    public bool CanSelectFirst =>
        !_disposed
        && IsOpen
        && !_suspended
        && _blamePin is null
        && Entries.Count > 0
        && _selectedEntries.Count == 0
        && _pendingRestore is not { SelectionResolved: false };

    public DiffWhitespace Whitespace
    {
        get => _whitespace;
        set
        {
            if (_whitespace == value)
            {
                return;
            }

            _whitespace = value;
            if (_disposed || !IsOpen)
            {
                return;
            }

            if (_blamePin is { } pin)
            {
                if (!HasDiffSource)
                {
                    return;
                }

                if (_suspended)
                {
                    _diffNeedsReload = true;
                    CancellationSources.CancelAndDispose(ref _diffCancellation);
                    StopStaleTimer();
                    _diffVersion++;
                    DiffLines = null;
                    DiffHiddenNotice = null;
                    IsDiffOutdated = false;
                    return;
                }

                _ui.Observe(LoadPinnedDiffAsync(pin), "Load file history diff");
                return;
            }

            if (_selectedEntries.Count is not (1 or 2) || !HasDiffSource)
            {
                return;
            }

            if (_suspended)
            {
                _diffNeedsReload = true;
                CancellationSources.CancelAndDispose(ref _diffCancellation);
                StopStaleTimer();
                _diffVersion++;
                DiffLines = null;
                DiffHiddenNotice = null;
                IsDiffOutdated = false;
                return;
            }

            var selected = _selectedEntries;
            _ui.Observe(LoadDiffAsync(selected, BuildDiffHeader(selected)), "Load file history diff");
        }
    }

    public Task SetSelectionAsync(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        ArgumentNullException.ThrowIfNull(selected);
        ClearBlamePin(notify: true);
        SelectionNotice = null;
        var normalized = NormalizeSelection(selected);
        if (_publishingSelection && SameSelection(_selectedEntries, normalized))
        {
            if (!_autoSelecting)
            {
                return Task.CompletedTask;
            }

            _autoDiffStarted = true;
            HasPendingAutoSelectionDiff = false;
            return UpdateDiffForSelectionAsync(normalized);
        }

        HasPendingAutoSelectionDiff = false;
        _selectionIntentVersion++;
        _scrollIntentVersion++;
        CancelPendingRestore();
        SelectionNotice = null;
        if (_activeRun is { } run)
        {
            run.AutoSelectionDone = true;
        }

        PublishSelection(normalized);
        return UpdateDiffForSelectionAsync(normalized);
    }

    public Task ShowSelectionAsync(IReadOnlyList<FileHistoryEntry> selected) => SetSelectionAsync(selected);

    public Task SelectFirstAsync()
    {
        if (_disposed || Entries.Count == 0)
        {
            return Task.CompletedTask;
        }

        return SetSelectionAsync([Entries[0]]);
    }

    public void NotifyUserScrolled()
    {
        if (_disposed)
        {
            return;
        }

        _scrollIntentVersion++;
        if (_pendingRestore is { } pending)
        {
            pending.Anchor = null;
        }
    }

    internal bool IsCurrentScrollRestore(FileHistoryScrollRestore request)
    {
        if (_disposed || !IsOpen || _suspended)
        {
            return false;
        }

        return request.RunVersion == _loadVersion
            && request.ContextVersion == _contextVersion
            && request.ScrollIntentVersion == _scrollIntentVersion
            && Entries.IndexOfSha(request.Target.Sha) >= 0;
    }

    internal FileHistoryRestoreState CaptureRestoreState()
    {
        var shas = _pendingRestore is { SelectionResolved: false } pending
            ? pending.Shas
            : _selectedEntries.Select(entry => entry.Sha).ToArray();
        var anchor = FirstVisibleEntry?.Invoke() ?? _pendingRestore?.Anchor;
        return new FileHistoryRestoreState(shas, anchor, _selectionIntentVersion, _scrollIntentVersion);
    }

    internal FileHistoryRestoreState CaptureEmptyRestoreState() =>
        new([], null, _selectionIntentVersion, _scrollIntentVersion);

    internal IEnumerable<string> PendingRestoreShas =>
        _pendingRestore is { } pending ? pending.Shas : [];

    internal Task RefreshAsync()
    {
        if (_disposed || _lastQuery is not { } query)
        {
            return Task.CompletedTask;
        }

        var restore = CaptureRestoreState();
        return StartLoad(query, _lastLegacyHeader, restore);
    }

    internal Task RefreshAsync(PathHistoryQuery query, FileHistoryRestoreState? restoreState)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        var restore = restoreState is null
            ? new FileHistoryRestoreState([], null, _selectionIntentVersion, _scrollIntentVersion)
            : restoreState.SelectionIntentVersion < _selectionIntentVersion
                ? CaptureRestoreState()
                : restoreState;
        return StartLoad(query, legacyHeaderPath: null, restore);
    }

    internal PathHistoryQuery? CurrentQuery => _lastQuery;

    internal bool IsSuspended => _suspended;

    internal Task ResumeAsync()
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        _suspended = false;
        OnPropertyChanged(nameof(CanSelectFirst));
        if (!IsOpen || HasReachedEnd is false || IsLoading || CanRetry)
        {
            return Task.CompletedTask;
        }

        if (_blamePin is { } pin)
        {
            return HasDiffSource && (_diffNeedsReload || DiffLines is null || IsDiffOutdated)
                ? LoadPinnedDiffAsync(pin)
                : Task.CompletedTask;
        }

        if (_selectedEntries.Count is 1 or 2 && HasDiffSource
            && (_diffNeedsReload || DiffLines is null || IsDiffOutdated))
        {
            var selected = _selectedEntries;
            return LoadDiffAsync(selected, BuildDiffHeader(selected));
        }

        return Task.CompletedTask;
    }

    public void Suspend()
    {
        if (_disposed)
        {
            return;
        }

        CancelActiveRun();
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _contextVersion++;
        _diffVersion++;
        IsLoading = false;
        _suspended = true;
        OnPropertyChanged(nameof(CanSelectFirst));
    }

    public void ResetContext()
    {
        if (_disposed)
        {
            return;
        }

        CancelActiveRun();
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _contextVersion++;
        _diffVersion++;
        _lastQuery = null;
        _lastLegacyHeader = null;
        _currentQuery = null;
        _legacyFormat = false;
        _suspended = false;
        _pendingRestore = null;
        ClearBlamePin(notify: true);
        _selectedEntries = EmptySelection;
        HasPendingAutoSelectionDiff = false;
        SelectedEntry = null;
        SelectionNotice = null;
        Entries.Replace([]);
        Header = "History";
        Summary = string.Empty;
        IsLoading = false;
        HasReachedEnd = false;
        CanRetry = false;
        DiffHeader = "Select a commit to view changes.";
        DiffLines = null;
        DiffHiddenNotice = null;
        IsDiffOutdated = false;
        NotifySelectionChanged();
        NotifyBrowserActionChanged();
    }

    private void ResetSelectionForLoad(FileHistoryRestoreState? restoreState)
    {
        _selectedEntries = EmptySelection;
        HasPendingAutoSelectionDiff = false;
        SelectedEntry = null;
        SelectionNotice = null;
        _pendingRestore = restoreState is null
            ? null
            : new PendingRestore(restoreState.SelectedShas, restoreState.Anchor, restoreState.ScrollIntentVersion);
        NotifySelectionChanged();
    }

    private void ResetSelectionState()
    {
        _pendingRestore = null;
        _selectedEntries = EmptySelection;
        HasPendingAutoSelectionDiff = false;
        SelectedEntry = null;
        SelectionNotice = null;
        NotifySelectionChanged();
    }

    private void CancelPendingRestore()
    {
        if (_pendingRestore is null)
        {
            return;
        }

        _pendingRestore = null;
        OnPropertyChanged(nameof(CanSelectFirst));
    }

    private IReadOnlyList<FileHistoryEntry> NormalizeSelection(IReadOnlyList<FileHistoryEntry> selected)
    {
        var indexes = new SortedSet<int>();
        foreach (var entry in selected)
        {
            if (entry is null)
            {
                continue;
            }

            var index = Entries.IndexOfSha(entry.Sha);
            if (index >= 0)
            {
                indexes.Add(index);
            }
        }

        if (indexes.Count == 0)
        {
            return EmptySelection;
        }

        var result = new FileHistoryEntry[indexes.Count];
        var position = 0;
        foreach (var index in indexes)
        {
            result[position++] = Entries[index];
        }

        return Array.AsReadOnly(result);
    }

    private IReadOnlyList<FileHistoryEntry> ResolveShas(IReadOnlyList<string> shas, out bool allFound)
    {
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        var indexes = new SortedSet<int>();
        foreach (var sha in shas)
        {
            if (!distinct.Add(sha))
            {
                continue;
            }

            var index = Entries.IndexOfSha(sha);
            if (index >= 0)
            {
                indexes.Add(index);
            }
        }

        allFound = indexes.Count == distinct.Count;
        if (indexes.Count == 0)
        {
            return EmptySelection;
        }

        var result = new FileHistoryEntry[indexes.Count];
        var position = 0;
        foreach (var index in indexes)
        {
            result[position++] = Entries[index];
        }

        return Array.AsReadOnly(result);
    }

    private void PublishSelection(IReadOnlyList<FileHistoryEntry> selected)
    {
        _publishingSelection = true;
        try
        {
            _selectedEntries = selected;
            SelectedEntry = selected.Count > 0 ? selected[0] : null;
            NotifySelectionChanged();
        }
        finally
        {
            _publishingSelection = false;
        }
    }

    private static bool SameSelection(IReadOnlyList<FileHistoryEntry> left, IReadOnlyList<FileHistoryEntry> right) =>
        left.Count == right.Count
        && left.Zip(right).All(pair => string.Equals(pair.First.Sha, pair.Second.Sha, StringComparison.Ordinal));

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedEntries));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(CanSelectFirst));
    }

    private void OnBatchSelection(LoadRun run)
    {
        OnPropertyChanged(nameof(CanSelectFirst));
        if (TryHandlePinOnBatch())
        {
            return;
        }

        if (_pendingRestore is { SelectionResolved: false } pending)
        {
            if (pending.Shas.Count == 0)
            {
                return;
            }

            var resolved = ResolveShas(pending.Shas, out var allFound);
            if (allFound)
            {
                pending.SelectionResolved = true;
                SelectionNotice = null;
                PublishSelection(resolved);
                ObserveDiff(UpdateDiffForSelectionAsync(resolved));
            }

            return;
        }

        if (run.AutoSelectAllowed
            && !run.AutoSelectionDone
            && Entries.Count > 0
            && _selectedEntries.Count == 0
            && _selectionIntentVersion == run.SelectionIntentAtStart)
        {
            run.AutoSelectionDone = true;
            var selected = NormalizeSelection([Entries[0]]);
            if (selected.Count == 1)
            {
                DiffHeader = BuildDiffHeader(selected);
            }

            _autoSelecting = true;
            _autoDiffStarted = false;
            HasPendingAutoSelectionDiff = true;
            try
            {
                PublishSelection(selected);
            }
            finally
            {
                _autoSelecting = false;
            }

            if (_autoDiffStarted)
            {
                HasPendingAutoSelectionDiff = false;
            }
        }
    }

    private void OnLoadCompleteSelection(LoadRun run)
    {
        OnPropertyChanged(nameof(CanSelectFirst));
        if (TryHandlePinOnComplete())
        {
            return;
        }

        if (_pendingRestore is not { } pending)
        {
            return;
        }

        if (!pending.SelectionResolved)
        {
            if (pending.Shas.Count == 0)
            {
                PublishSelection(EmptySelection);
                SelectionNotice = null;
                ObserveDiff(UpdateDiffForSelectionAsync(EmptySelection));
            }
            else
            {
                var found = ResolveShas(pending.Shas, out var allFound);
                PublishSelection(found);
                SelectionNotice = found.Count == 0
                    ? "Selected commits are no longer in this history."
                    : allFound ? null : "Some selected commits are no longer in this history.";
                ObserveDiff(UpdateDiffForSelectionAsync(found));
            }

            pending.SelectionResolved = true;
        }

        var anchor = pending.Anchor;
        var anchorIntent = pending.ScrollIntentVersion;
        _pendingRestore = null;
        OnPropertyChanged(nameof(CanSelectFirst));
        RequestScrollRestore(anchor, anchorIntent);
    }

    private void OnLoadErrorSelection(LoadRun run)
    {
        OnPropertyChanged(nameof(CanSelectFirst));
        if (TryHandlePinOnError())
        {
            return;
        }

        if (_pendingRestore is { SelectionResolved: false })
        {
            SelectionNotice = "History is incomplete. Retry.";
        }
        else if (_pendingRestore is not null)
        {
            _pendingRestore = null;
            OnPropertyChanged(nameof(CanSelectFirst));
        }
    }

    private void RequestScrollRestore(FileHistoryPlace? anchor, int scrollIntentVersion)
    {
        if (anchor is null || _disposed || _suspended || !IsOpen || Entries.Count == 0)
        {
            return;
        }

        if (_scrollIntentVersion != scrollIntentVersion)
        {
            return;
        }

        var foundIndex = Entries.IndexOfSha(anchor.Sha);
        if (foundIndex >= 0)
        {
            ScrollRestoreRequested?.Invoke(
                this,
                new FileHistoryScrollRestore(
                    new FileHistoryPlace(anchor.Sha, anchor.Offset, foundIndex),
                    _loadVersion,
                    _contextVersion,
                    _scrollIntentVersion,
                    IsNearest: false));
            return;
        }

        var nearest = Math.Clamp(anchor.Index, 0, Entries.Count - 1);
        var entry = Entries[nearest];
        ScrollRestoreRequested?.Invoke(
            this,
            new FileHistoryScrollRestore(
                new FileHistoryPlace(entry.Sha, anchor.Offset, nearest),
                _loadVersion,
                _contextVersion,
                _scrollIntentVersion,
                IsNearest: true));
    }

    private void ObserveDiff(Task task)
    {
        if (task.IsCompleted)
        {
            if (task.IsFaulted)
            {
                _ = task.Exception;
            }

            return;
        }

        _ui.Observe(task, "Load file history diff");
    }

    private string ZeroHeader() => _legacyFormat ? "Select a commit" : "Select a commit to view changes.";

    private string ManyHeader() =>
        _legacyFormat
            ? "Select one commit for diff or two commits to compare"
            : "Select one commit for diff or two to compare.";

    private string NodeText()
    {
        if (_currentQuery is not { } query)
        {
            return string.Empty;
        }

        if (query.Path.Length == 0)
        {
            return "repository root";
        }

        var path = DisplayText.EscapeForDisplay(query.Path);
        return query.IsFolder ? $"{path} (folder)" : $"{path} (file)";
    }

    private string BuildDiffHeader(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (selected.Count == 1)
        {
            var entry = selected[0];
            return _legacyFormat
                ? $"{entry.ShortSha}  {entry.Subject}"
                : $"Changes in {NodeText()}: {entry.ShortSha} {entry.Subject}";
        }

        var from = selected[1];
        var to = selected[0];
        return _legacyFormat
            ? $"{from.ShortSha} to {to.ShortSha}"
            : $"Compare {NodeText()}: {from.ShortSha} \u2192 {to.ShortSha}";
    }

    private Task UpdateDiffForSelectionAsync(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        if (!IsOpen)
        {
            DiffLines = null;
            return Task.CompletedTask;
        }

        if (selected.Count == 0)
        {
            ClearDiffNow(ZeroHeader());
            return Task.CompletedTask;
        }

        if (selected.Count > 2)
        {
            ClearDiffNow(ManyHeader());
            return Task.CompletedTask;
        }

        if (_suspended)
        {
            _diffNeedsReload = HasDiffSource;
            CancellationSources.CancelAndDispose(ref _diffCancellation);
            StopStaleTimer();
            _diffVersion++;
            IsDiffOutdated = false;
            DiffHeader = BuildDiffHeader(selected);
            DiffLines = null;
            DiffHiddenNotice = null;
            return Task.CompletedTask;
        }

        var header = BuildDiffHeader(selected);
        if (!HasDiffSource)
        {
            SetHeaderOnly(header);
            return Task.CompletedTask;
        }

        return LoadDiffAsync(selected, header);
    }

    private sealed class PendingRestore
    {
        public PendingRestore(IReadOnlyList<string> shas, FileHistoryPlace? anchor, int scrollIntentVersion)
        {
            Shas = shas;
            Anchor = anchor;
            ScrollIntentVersion = scrollIntentVersion;
        }

        public IReadOnlyList<string> Shas { get; }

        public FileHistoryPlace? Anchor { get; set; }

        public int ScrollIntentVersion { get; }

        public bool SelectionResolved { get; set; }
    }
}
