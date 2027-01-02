using Woodpile.Git.Blame;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public sealed partial class FileHistoryViewModel
{
    private const string PinnedPathMissingMessage = "The file path for this commit is not available.";

    private BlamePin? _blamePin;
    private long _blamePinVersion;

    public string BlameToolTip => CanBlame
        ? "Show who changed each line of the selected version. Shortcut: Ctrl+Shift+A"
        : "Blame is not available for a submodule.";

    /// <summary>The blame of the selected version. Null without a selection and for a submodule.</summary>
    public async Task<BlameTarget?> ReadBlameTargetAsync()
    {
        var entry = SelectedEntry;
        if (entry is null || await IsSubmoduleAsync(entry) || !Equals(entry, SelectedEntry))
        {
            return null;
        }

        return new BlameTarget(entry.Path, entry.Sha);
    }

    partial void OnSelectedEntryChanged(FileHistoryEntry? value)
    {
        if (value is not null && _session is not null)
        {
            _ui.Observe(UpdateCanBlameAsync(value), "Check blame");
        }
    }

    private async Task UpdateCanBlameAsync(FileHistoryEntry entry)
    {
        var isSubmodule = await IsSubmoduleAsync(entry);
        if (!_disposed && Equals(entry, SelectedEntry))
        {
            CanBlame = !isSubmodule;
        }
    }

    private async Task<bool> IsSubmoduleAsync(FileHistoryEntry entry) =>
        _session is not null
        && await new SubmoduleOps(_session.Runner).IsSubmoduleAtAsync(_session.RepoPath, entry.Sha, entry.Path);

    public bool IsBlamePinned => _blamePin is not null;

    public bool CanReturnToHistory => !_disposed && _blamePin is not null;

    public Task ShowBlameCommitAsync(PathHistoryQuery query, BlameCommit commit, CancellationToken cancellationToken = default) =>
        ShowBlameCommitAsync(query, commit, previous: null, cancellationToken);

    internal Task ShowBlameCommitAsync(
        PathHistoryQuery query,
        BlameCommit commit,
        FileHistoryRestoreState? previous,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(commit);
        if (_disposed || cancellationToken.IsCancellationRequested || commit.IsUncommitted || commit.Sha.Length == 0)
        {
            return Task.CompletedTask;
        }

        var previousState = _blamePin?.Previous ?? previous;
        if (previousState is null && _lastQuery == query)
        {
            previousState = CaptureRestoreState();
        }

        var sameOpenQuery = _lastQuery == query && _currentQuery == query && IsOpen;
        if (sameOpenQuery && !_suspended)
        {
            return ApplyBlamePinAsync(commit, query, previousState, cancellationToken);
        }

        if (sameOpenQuery && _suspended && HasReachedEnd && !IsLoading && !CanRetry)
        {
            _suspended = false;
            OnPropertyChanged(nameof(CanSelectFirst));
            return ApplyBlamePinAsync(commit, query, previousState, cancellationToken);
        }

        return StartLoad(
            query,
            _lastQuery == query ? _lastLegacyHeader : null,
            restoreState: null,
            new BlamePinRequest(commit, previousState, cancellationToken));
    }

    public Task ReturnToHistoryAsync()
    {
        if (_disposed || _blamePin is not { } pin)
        {
            return Task.CompletedTask;
        }

        var sameQuery = _currentQuery == pin.Query && _lastQuery == pin.Query;
        var previous = pin.Previous;
        var selectionIntentAtStart = pin.SelectionIntentAtStart;
        ClearBlamePin(notify: true);
        SelectionNotice = null;
        if (!sameQuery || _selectionIntentVersion != selectionIntentAtStart)
        {
            return Task.CompletedTask;
        }

        var shas = previous.SelectedShas;
        var anchor = previous.Anchor;
        var scrollIntent = previous.ScrollIntentVersion;
        if (shas.Count == 0)
        {
            _activeRun?.AutoSelectionDone = true;
            PublishSelection(EmptySelection);
            var task = UpdateDiffForSelectionAsync(EmptySelection);
            RequestScrollRestore(anchor, scrollIntent);
            return task;
        }

        var found = ResolveShas(shas, out var allFound);
        if (allFound)
        {
            _activeRun?.AutoSelectionDone = true;
            PublishSelection(found);
            var task = UpdateDiffForSelectionAsync(found);
            RequestScrollRestore(anchor, scrollIntent);
            return task;
        }

        if (HasReachedEnd && !IsLoading && !CanRetry)
        {
            _activeRun?.AutoSelectionDone = true;
            PublishSelection(found);
            SelectionNotice = found.Count == 0
                ? "Selected commits are no longer in this history."
                : "Some selected commits are no longer in this history.";
            var task = UpdateDiffForSelectionAsync(found);
            RequestScrollRestore(anchor, scrollIntent);
            return task;
        }

        _pendingRestore = new PendingRestore(shas, anchor, scrollIntent);
        _activeRun?.AutoSelectionDone = true;
        if (CanRetry || (!IsLoading && !HasReachedEnd))
        {
            SelectionNotice = "History is incomplete. Retry.";
        }

        ClearDiffNow(ZeroHeader());
        return Task.CompletedTask;
    }

    private Task ApplyBlamePinAsync(
        BlameCommit commit,
        PathHistoryQuery query,
        FileHistoryRestoreState? previous,
        CancellationToken token)
    {
        if (_disposed || token.IsCancellationRequested || commit.IsUncommitted || commit.Sha.Length == 0)
        {
            return Task.CompletedTask;
        }

        var previousState = _blamePin?.Previous ?? previous ?? CaptureRestoreState();
        var wasPinned = _blamePin is not null;
        _blamePin = null;
        _blamePinVersion++;
        _pendingRestore = null;
        HasPendingAutoSelectionDiff = false;
        _selectedEntries = EmptySelection;
        SelectedEntry = null;
        SelectionNotice = null;
        _activeRun?.AutoSelectionDone = true;
        NotifySelectionChanged();

        var index = Entries.IndexOfSha(commit.Sha);
        if (index >= 0)
        {
            if (wasPinned)
            {
                NotifyPinChanged();
            }

            var entry = Entries[index];
            var selected = Array.AsReadOnly(new[] { entry });
            PublishSelection(selected);
            RequestScrollRestore(new FileHistoryPlace(entry.Sha, 0, index), _scrollIntentVersion);
            return UpdateDiffForSelectionAsync(selected);
        }

        var pin = new BlamePin(
            ++_blamePinVersion,
            commit,
            query,
            previousState,
            _selectionIntentVersion,
            _scrollIntentVersion,
            token);
        _blamePin = pin;
        NotifyPinChanged();

        if (HasReachedEnd && !IsLoading && !CanRetry)
        {
            SelectionNotice = NotListedMessage(commit);
        }
        else if (CanRetry || (!IsLoading && !HasReachedEnd))
        {
            SelectionNotice = null;
        }
        else
        {
            SelectionNotice = LocatingMessage(commit);
        }

        ClearDiffNow(BuildPinnedHeader(commit));
        return StartPinnedDiff(pin);
    }

    private Task StartPinnedDiff(BlamePin pin) =>
        IsPinCurrent(pin) ? LoadPinnedDiffAsync(pin) : Task.CompletedTask;

    private Task LoadPinnedDiffAsync(BlamePin pin)
    {
        if (_disposed || !IsPinCurrent(pin))
        {
            return Task.CompletedTask;
        }

        if (string.IsNullOrEmpty(pin.Commit.Path))
        {
            CancellationSources.CancelAndDispose(ref _diffCancellation);
            StopStaleTimer();
            _diffVersion++;
            IsDiffOutdated = false;
            DiffHeader = PinnedPathMissingMessage;
            DiffHiddenNotice = null;
            DiffLines = [];
            DiffImages = null;
            return Task.CompletedTask;
        }

        return LoadDiffCoreAsync(EmptySelection, pin, BuildPinnedHeader(pin.Commit));
    }

    private bool IsPinCurrent(BlamePin pin) =>
        !_disposed
        && ReferenceEquals(_blamePin, pin)
        && _blamePinVersion == pin.Version
        && _currentQuery == pin.Query
        && !pin.Token.IsCancellationRequested;

    private bool TryHandlePinOnBatch()
    {
        if (_blamePin is not { } pin)
        {
            return false;
        }

        if (!IsPinCurrent(pin))
        {
            ClearStaleBlamePin(pin);
            return true;
        }

        TryLocatePinnedEntry(pin);
        return true;
    }

    private bool TryHandlePinOnComplete()
    {
        if (_blamePin is not { } pin)
        {
            return false;
        }

        if (!IsPinCurrent(pin))
        {
            ClearStaleBlamePin(pin);
            return true;
        }

        if (TryLocatePinnedEntry(pin))
        {
            return true;
        }

        if (!IsPinCurrent(pin))
        {
            return true;
        }

        if (Entries.IndexOfSha(pin.Commit.Sha) >= 0)
        {
            if (SelectionNotice == LocatingMessage(pin.Commit))
            {
                SelectionNotice = null;
            }

            return true;
        }

        SelectionNotice = NotListedMessage(pin.Commit);
        return true;
    }

    private bool TryHandlePinOnError()
    {
        if (_blamePin is not { } pin)
        {
            return false;
        }

        if (!IsPinCurrent(pin))
        {
            ClearStaleBlamePin(pin);
            return true;
        }

        if (SelectionNotice == LocatingMessage(pin.Commit))
        {
            SelectionNotice = null;
        }

        return true;
    }

    private void ClearStaleBlamePin(BlamePin pin)
    {
        ClearBlamePin(notify: true);
        if (SelectionNotice == LocatingMessage(pin.Commit) || SelectionNotice == NotListedMessage(pin.Commit))
        {
            SelectionNotice = null;
        }
    }

    private bool TryLocatePinnedEntry(BlamePin pin)
    {
        if (!IsPinCurrent(pin))
        {
            return false;
        }

        var index = Entries.IndexOfSha(pin.Commit.Sha);
        if (index < 0)
        {
            return false;
        }

        if (_selectionIntentVersion != pin.SelectionIntentAtStart)
        {
            ClearBlamePin(notify: true);
            SelectionNotice = null;
            return false;
        }

        if (_scrollIntentVersion != pin.ScrollIntentAtStart)
        {
            // The user moved the list while waiting; keep the pinned diff and the view position.
            if (SelectionNotice == LocatingMessage(pin.Commit))
            {
                SelectionNotice = null;
            }

            return false;
        }

        var entry = Entries[index];
        ClearBlamePin(notify: true);
        SelectionNotice = null;
        _activeRun?.AutoSelectionDone = true;
        var selected = Array.AsReadOnly(new[] { entry });
        PublishSelection(selected);
        RequestScrollRestore(new FileHistoryPlace(entry.Sha, 0, index), _scrollIntentVersion);
        ObserveDiff(UpdateDiffForSelectionAsync(selected));
        return true;
    }

    private void ClearBlamePin(bool notify)
    {
        if (_blamePin is null)
        {
            return;
        }

        _blamePin = null;
        _blamePinVersion++;
        if (notify)
        {
            NotifyPinChanged();
        }
    }

    private void NotifyPinChanged()
    {
        OnPropertyChanged(nameof(IsBlamePinned));
        OnPropertyChanged(nameof(CanReturnToHistory));
        OnPropertyChanged(nameof(CanSelectFirst));
    }

    private string BuildPinnedHeader(BlameCommit commit) =>
        $"Changes in {DisplayText.EscapeForDisplay(commit.Path)} ({(_currentQuery is { } query ? NodeNoun(query) : "file")}): {commit.ShortSha} {commit.Summary}";

    private static string LocatingMessage(BlameCommit commit) =>
        $"Locating {commit.ShortSha} in this history\u2026";

    private static string NotListedMessage(BlameCommit commit) =>
        $"Commit {commit.ShortSha} from Blame is not listed in this path history.";

    private sealed record BlamePinRequest(
        BlameCommit Commit,
        FileHistoryRestoreState? Previous,
        CancellationToken Token);

    private sealed record BlamePin(
        long Version,
        BlameCommit Commit,
        PathHistoryQuery Query,
        FileHistoryRestoreState Previous,
        int SelectionIntentAtStart,
        int ScrollIntentAtStart,
        CancellationToken Token);
}
