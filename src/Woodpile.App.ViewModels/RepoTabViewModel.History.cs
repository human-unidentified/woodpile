using System.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Graph;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public HistoryColumnWidths HistoryColumns { get; } = new();

    public bool HasCustomGraphWidth { get; set; }

    [ObservableProperty]
    private int _maxGraphLane = -1;

    [ObservableProperty]
    private System.Collections.IList? _historyItems;

    [ObservableProperty]
    private string _historySummary = "Loading history...";

    public bool IsHistoryEmpty => HistorySummary is not "Loading history..." && HistoryItems is not { Count: > 0 };

    partial void OnHistorySummaryChanged(string value)
    {
        OnPropertyChanged(nameof(IsHistoryEmpty));
        OnPropertyChanged(nameof(HistoryTooltip));
        OnPropertyChanged(nameof(HistoryAccessibleName));
    }

    partial void OnHistoryItemsChanged(System.Collections.IList? value) => OnPropertyChanged(nameof(IsHistoryEmpty));

    // Survives a reload that is cancelled before it could select the commit again.
    private string? _shaToReselect;

    private int _jumpGeneration;

    // A commit from a branch comparison that must stay in the rows until a completed load includes it.
    private string? _pendingPinnedRevealSha;

    private int _pendingPinnedRevealGeneration;
    private bool _pendingPinnedRevealWasLoaded;

    private bool _isAllBranchesShown;

    private RunningHistoryLoad? _runningHistoryLoad;

    // The rows of a running load that the list does not show yet.
    private HistoryItemsSource? _loadingSource;

    private CancellationTokenSource? _historyLabelsCancellation;
    private IReadOnlyDictionary<string, IReadOnlyList<RefBadge>>? _refLabels;

    internal event Action? RefLabelsChanged;

    // Test seam (InternalsVisibleTo): pauses after each history batch so tests can observe incremental filtered rows.
    internal Func<int, CancellationToken, Task>? HistoryBatchGateForTests { get; set; }

    public event Action? HistoryRowsReplacing;

    /// <summary>True: the list scrolls to the selected commit. False: it goes to the given place.</summary>
    public event Action<bool, HistoryPlace?>? HistoryRowsReplaced;

    /// <summary>The selected commit is loaded now. The list marks it and does not scroll.</summary>
    public event Action? HistorySelectionRestored;

    /// <summary>The rows are the same commits with new labels.</summary>
    public event Action? HistoryLabelsUpdated;

    /// <summary>Gives the first commit in a scrolled list, else null.</summary>
    public Func<HistoryPlace?>? FirstVisibleRow { get; set; }

    /// <summary>The badges of a commit, or null while the refs are not read yet.</summary>
    internal IReadOnlyList<RefBadge>? LabelsOf(string sha) =>
        _refLabels is null ? null : _refLabels.TryGetValue(sha, out var labels) ? labels : [];

    private void SetRefLabels(IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> labels)
    {
        _refLabels = labels;
        RefLabelsChanged?.Invoke();
    }

    public Task LoadHistoryAsync() => LoadHistoryAsync(revealSha: null, jumpGeneration: null, pinnedRevision: null);

    /// <returns>True when the load selected the commit to reveal.</returns>
    private async Task<bool> LoadHistoryAsync(
        string? revealSha,
        int? jumpGeneration = null,
        string? pinnedRevision = null,
        bool includePendingPin = true)
    {
        if (_disposed)
        {
            return false;
        }

        if (includePendingPin && revealSha is null && _pendingPinnedRevealSha is { Length: > 0 } pendingReveal)
        {
            revealSha = pendingReveal;
            jumpGeneration ??= _pendingPinnedRevealGeneration;
        }

        var pinnedForLoad = includePendingPin ? pinnedRevision ?? _pendingPinnedRevealSha : null;
        var pendingGenerationForLoad = pinnedForLoad is not null
            && string.Equals(_pendingPinnedRevealSha, pinnedForLoad, StringComparison.Ordinal)
            ? _pendingPinnedRevealGeneration
            : (int?)null;
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _historyLabelsCancellation);
        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        _historyVersion = (_lastRefsOutput, HeadSha);
        _historyTips = null;
        _loadingSource = null;
        var token = cancellation.Token;
        CancelAndDispose(ref _searchCancellation);
        _searchGeneration++;
        CancelAndDispose(ref _filterCancellation);
        _filterGeneration++;
        _filterAwaitingApply = false;

        var capturedPin = revealSha == pinnedForLoad && jumpGeneration == pendingGenerationForLoad
            ? pendingGenerationForLoad
            : null;
        var runningLoad = new RunningHistoryLoad(capturedPin, token);
        _runningHistoryLoad = runningLoad;
        _pendingPinnedRevealWasLoaded = false;

        var historyIndex = new HistoryIndex();
        var isRevealed = false;
        var readingHistory = false;
        try
        {
            if (pinnedForLoad is { } pin && await Session.IsObjectMissingAsync(pin, token).ConfigureAwait(false))
            {
                await _ui.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        FulfillPendingPinnedReveal(pin, pendingGenerationForLoad);
                    }
                });
                if (string.Equals(revealSha, pin, StringComparison.Ordinal))
                {
                    revealSha = null;
                }

                pinnedForLoad = null;
            }

            var headTask = TryReadHeadAsync(token);
            var refsTask = TryReadRefsAsync(token);
            var unpushedTask = TryReadUnpushedAsync(token);
            var worktreesTask = WorktreeList.TryReadWorktreesAsync(token);
            var head = await headTask.ConfigureAwait(false);
            var refsSnapshot = await refsTask.ConfigureAwait(false);
            IReadOnlyList<RefInfo> refs = refsSnapshot?.Refs ?? [];
            var unpushed = await unpushedTask.ConfigureAwait(false);
            var worktrees = await worktreesTask.ConfigureAwait(false);
            var worktreeAgents = await WorktreeList.ReadWorktreeAgentMapAsync(worktrees, token).ConfigureAwait(false);
            var labelsBySha = BuildRefLabels(refs, head, worktrees, RepoPath, worktreeAgents);
            var source = new HistoryItemsSource(historyIndex, head?.Sha, labelsBySha, HistoryColumns, unpushed);
            string? selectedSha = null;
            var showAllBranches = ShowAllBranches;
            var tips = HistoryTips.Create(showAllBranches, refs, head?.Sha, ReadShallowStamp());
            var isShown = true;
            var isSelectionPending = false;
            var maxLane = -1;

            void DropStaleReveal()
            {
                if (jumpGeneration is { } generation && generation != _jumpGeneration && revealSha is not null)
                {
                    revealSha = null;
                    selectedSha = CommitDetails.SelectedCommit?.Sha ?? _shaToReselect;
                }
            }

            void ShowNewRows()
            {
                DropStaleReveal();
                isShown = true;
                _historySource = source;
                _loadingSource = null;
                // Later batches can have more lanes, so the column must not get narrower before the load ends.
                MaxGraphLane = Math.Max(MaxGraphLane, maxLane);
                _isAllBranchesShown = showAllBranches;
                // The search or filter view runs again at the end of the load. Until then its old rows stay.
                if (IsSearchActive || HasActiveFilter)
                {
                    return;
                }

                var place = FirstVisibleRow?.Invoke();
                HistoryRowsReplacing?.Invoke();
                try
                {
                    CommitDetails.ResetCommitComparison();
                    HistoryItems = source;
                    isSelectionPending = !TrySelectCommit();
                }
                finally
                {
                    HistoryRowsReplaced?.Invoke(isRevealed, place);
                }
            }

            bool TrySelectCommit()
            {
                DropStaleReveal();
                var isReveal = revealSha is not null && !isRevealed;
                if (!TrySelect(isReveal ? revealSha : CommitDetails.SelectedCommit?.Sha ?? selectedSha))
                {
                    return false;
                }

                if (isReveal)
                {
                    isRevealed = true;
                }

                return true;
            }

            bool TrySelect(string? sha)
            {
                if (sha is null)
                {
                    return true;
                }

                if (source.IndexOfSha(sha) is not (var index and >= 0) || source[index] is not HistoryRow row)
                {
                    return false;
                }

                CommitDetails.SelectReloadedCommit(row);
                return true;
            }

            void AddRows(List<Commit> commits, List<GraphRow> rows, int rowsMaxLane)
            {
                DropStaleReveal();
                var startIndex = source.Count;
                source.AddBatch(commits, rows);
                AppendFilteredBatch(source, startIndex, source.Count);
                maxLane = Math.Max(maxLane, rowsMaxLane);
                if (!isShown)
                {
                    // The search or filter view uses the old rows until it runs again.
                    if (IsSearchActive || HasActiveFilter || !HistoryReloadRule.CanShow(
                        source.IndexOfSha,
                        source.Count,
                        sha => _historySource?.IndexOfSha(sha) ?? -1,
                        revealSha,
                        CommitDetails.SelectedCommit?.Sha ?? selectedSha,
                        FirstVisibleRow?.Invoke()?.Sha))
                    {
                        return;
                    }

                    ShowNewRows();
                }
                else if (isSelectionPending && !IsSearchActive && !HasActiveFilter && TrySelectCommit())
                {
                    isSelectionPending = false;
                    HistorySelectionRestored?.Invoke();
                }

                if (maxLane > MaxGraphLane)
                {
                    MaxGraphLane = maxLane;
                }

                if (!IsSearchActive)
                {
                    if (HasActiveFilter && _filterSource is not null && ReferenceEquals(_filterSource.Index, source.Index))
                    {
                        UpdateFilterCountSummary();
                    }
                    else if (!HasActiveFilter)
                    {
                        HistorySummary = FormatHistoryCount(source.Count);
                    }
                }
            }

            await _ui.InvokeAsync(async () =>
            {
                if (!token.IsCancellationRequested)
                {
                    await ShowInitialRefsAsync(refsSnapshot, worktrees, token);
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    DropStaleReveal();
                    selectedSha = revealSha ?? CommitDetails.SelectedCommit?.Sha ?? _shaToReselect;
                    _shaToReselect = selectedSha;
                    _historyVersion = (refsSnapshot?.RawOutput ?? string.Empty, head is { IsDetached: true } ? head.Sha ?? string.Empty : string.Empty);
                    _historyTips = tips;
                    SetRefLabels(labelsBySha);
                    if (_historySource is { Count: > 0 }
                        && (IsSearchActive || HasActiveFilter || (!CommitDetails.IsComparingCommits && ReferenceEquals(HistoryItems, _historySource))))
                    {
                        isShown = false;
                        _loadingSource = source;
                        if (revealSha is not null
                            || ((IsSearchActive || HasActiveFilter)
                                && (_isAllBranchesShown != showAllBranches || HistoryItems is { Count: 0 })))
                        {
                            HistorySummary = "Loading history...";
                        }

                        return;
                    }

                    _historySource = source;
                    _isAllBranchesShown = showAllBranches;
                    _activeSearchSource = null;
                    IsSearchActive = false;
                    ForgetPlaceBeforeSearch();
                    SearchStatusChanged?.Invoke(null);
                    CommitDetails.ResetCommitComparison();
                    CommitDetails.SelectedCommit = null;
                    _filterMatchSource = source;
                    _filterMatches = [];
                    _filterSource = null;
                    if (HasActiveFilter)
                    {
                        _filterMatchLookup = [];
                        _filterSource = new SearchResultsSource(source);
                        HistoryItems = _filterSource;
                    }
                    else
                    {
                        _filterMatchLookup = null;
                        HistoryItems = source;
                    }

                    HistorySummary = "Loading history...";
                }
            });

            if (!showAllBranches && head?.Sha is null)
            {
                await _ui.InvokeAsync(async () =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    DropStaleReveal();
                    if (!isShown)
                    {
                        if (!IsSearchActive && !HasActiveFilter)
                        {
                            selectedSha = null;
                            CommitDetails.SelectedCommit = null;
                        }

                        ShowNewRows();
                    }

                    if (IsSearchActive || HasActiveFilter)
                    {
                        await ApplyResultViewAfterLoadAsync(source, token);
                        return;
                    }

                    HistorySummary = "0 commits";
                    RefreshFilterAuthors();
                    if (IsSearchActive)
                    {
                        ScheduleSearch(SearchText);
                    }
                });
                return false;
            }

            var scope = showAllBranches
                ? HistoryScope.AllBranches
                : HistoryScope.ForCurrentBranch(refs, head);
            if (!string.IsNullOrEmpty(pinnedForLoad))
            {
                scope = scope.WithRevision(pinnedForLoad);
            }
            var layout = new GraphLayout();
            var batchCommits = new List<Commit>(BatchSize);
            var batchRows = new List<GraphRow>(BatchSize);
            var batchMaxLane = -1;
            var batchNumber = 0;

            readingHistory = true;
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
                    await _ui.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        AddRows(commitsToAdd, rowsToAdd, maxLaneToAdd);
                    });
                    if (!token.IsCancellationRequested)
                    {
                        await WaitForHistoryBatchGateAsync(++batchNumber, token).ConfigureAwait(false);
                    }
                }
            }

            readingHistory = false;
            if (batchCommits.Count > 0)
            {
                var commitsToAdd = batchCommits;
                var rowsToAdd = batchRows;
                var maxLaneToAdd = batchMaxLane;
                await _ui.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    AddRows(commitsToAdd, rowsToAdd, maxLaneToAdd);
                });
                if (!token.IsCancellationRequested)
                {
                    await WaitForHistoryBatchGateAsync(++batchNumber, token).ConfigureAwait(false);
                }
            }

            if (!token.IsCancellationRequested)
            {
                var ignoredMissingPin = pinnedForLoad is { } loadedPin && source.IndexOfSha(loadedPin) < 0
                    && await ConfirmMissingPinAsync(loadedPin, token).ConfigureAwait(false);
                await _ui.InvokeAsync(async () =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (ignoredMissingPin)
                    {
                        FulfillPendingPinnedReveal(pinnedForLoad, pendingGenerationForLoad);
                    }

                    DropStaleReveal();
                    if (!isShown)
                    {
                        ShowNewRows();
                    }

                    MaxGraphLane = maxLane;
                    _shaToReselect = null;
                    if (IsSearchActive || HasActiveFilter)
                    {
                        await ApplyResultViewAfterLoadAsync(source, token);
                        CompletePinnedRevealFromSource(source, pinnedForLoad, pendingGenerationForLoad, token);
                        return;
                    }

                    RefreshFilterAuthors();
                    if (isSelectionPending)
                    {
                        // The commit is not in the new history. After a failed reveal the old commit can be there.
                        if (CommitDetails.SelectedCommit is null || !TrySelect(CommitDetails.SelectedCommit.Sha))
                        {
                            CommitDetails.SelectedCommit = null;
                            if (!showAllBranches)
                            {
                                TrySelect(head?.Sha);
                            }
                        }

                        HistorySelectionRestored?.Invoke();
                    }

                    HistorySummary = FormatHistoryCount(source.Count);
                    // The user can scroll while the load runs. The default selection must not move the list then.
                    var keepsPlace = revealSha is null && FirstVisibleRow?.Invoke() is not null;
                    SelectDefault(selectedSha);
                    if (!showAllBranches)
                    {
                        SelectDefault(head?.Sha);
                    }

                    void SelectDefault(string? sha)
                    {
                        if (CommitDetails.SelectedCommit is not null || sha is null)
                        {
                            return;
                        }

                        if (keepsPlace)
                        {
                            TrySelect(sha);
                        }
                        else if (source.IndexOfSha(sha) is var index and >= 0)
                        {
                            CommitDetails.SelectedCommit = source[index] as HistoryRow;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(SearchText))
                    {
                        ScheduleSearch(SearchText);
                    }

                    CompletePinnedRevealFromSource(source, pinnedForLoad, pendingGenerationForLoad, token);
                });

                if (!token.IsCancellationRequested)
                {
                    _ui.Post(StartPathIndexBuild);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            if (readingHistory && pinnedForLoad is { } failedPin && !token.IsCancellationRequested
                && await ConfirmMissingPinAsync(failedPin, token).ConfigureAwait(false))
            {
                await _ui.InvokeAsync(async () =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    FulfillPendingPinnedReveal(failedPin, pendingGenerationForLoad);
                    var retryReveal = revealSha == failedPin ? null : revealSha;
                    isRevealed = await LoadHistoryAsync(retryReveal, jumpGeneration, includePendingPin: false);
                });
                return isRevealed;
            }

            await _ui.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    _historyTips = null;
                    _loadingSource = null;
                    HistorySummary = UiErrors.Failed(_fileLog, "Could not load the history. Try again.", exception);
                }
            });
        }
        catch (Exception exception)
        {
            await _ui.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    _historyTips = null;
                    _loadingSource = null;
                    HistorySummary = UiErrors.HistoryFailed(_fileLog, exception);
                }
            });
        }
        finally
        {
            Interlocked.CompareExchange(ref _runningHistoryLoad, null, runningLoad);
            runningLoad.Completion.TrySetResult();
        }

        return isRevealed;
    }

    private async Task<bool> ConfirmMissingPinAsync(string sha, CancellationToken cancellationToken)
    {
        try
        {
            return await Session.IsObjectMissingAsync(sha, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // If the probe fails, report the original git log failure.
            return false;
        }
    }

    /// <summary>Updates what the rows show about refs, HEAD and pushed commits, without "git log".</summary>
    private async Task UpdateHistoryLabelsAsync()
    {
        CancelAndDispose(ref _historyLabelsCancellation);
        var cancellation = new CancellationTokenSource();
        _historyLabelsCancellation = cancellation;
        var token = cancellation.Token;
        var version = (_lastRefsOutput, HeadSha);
        var refs = _lastRefs;
        var headSha = CurrentHeadSha();
        try
        {
            var unpushedTask = TryReadUnpushedAsync(token);
            var worktrees = await WorktreeList.TryReadWorktreesAsync(token).ConfigureAwait(false);
            var worktreeAgents = await WorktreeList.ReadWorktreeAgentMapAsync(worktrees, token).ConfigureAwait(false);
            var unpushed = await unpushedTask.ConfigureAwait(false);
            var labelsBySha = BuildRefLabels(refs, head: null, worktrees, RepoPath, worktreeAgents);
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                _historyVersion = version;
                _historySource?.UpdateLabels(headSha, labelsBySha, unpushed);
                _loadingSource?.UpdateLabels(headSha, labelsBySha, unpushed);
                HistoryLabelsUpdated?.Invoke();
                SetRefLabels(labelsBySha);
                if (!CommitDetails.IsComparingCommits
                    && CommitDetails.SelectedCommit is { } selected
                    && HistoryItems is IList shown
                    && IndexOfSourceSha(shown, selected.Sha) is var index and >= 0
                    && shown[index] is HistoryRow row)
                {
                    CommitDetails.SelectReloadedCommit(row);
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task SelectCommitByShaAsync(string sha, bool includePinnedRevision = false)
    {
        if (string.IsNullOrEmpty(sha) || _historySource is null)
        {
            return;
        }

        var reusesRunningPin = includePinnedRevision
            && _pendingPinnedRevealSha == sha
            && _runningHistoryLoad is { Token.IsCancellationRequested: false } load
            && load.PinnedRevealGeneration == _pendingPinnedRevealGeneration;
        var jumpGeneration = reusesRunningPin ? _jumpGeneration : ++_jumpGeneration;
        if (!includePinnedRevision)
        {
            ClearPendingPinnedReveal();
        }
        else if (!reusesRunningPin)
        {
            _pendingPinnedRevealSha = sha;
            _pendingPinnedRevealGeneration = jumpGeneration;
            _pendingPinnedRevealWasLoaded = false;
        }

        if (!string.IsNullOrEmpty(SearchText))
        {
            if (IsSearchActive)
            {
                // The end of the search then shows this commit, not the place from before the search.
                CommitDetails.SelectedCommit = null;
                _selectedInSearch = sha;
            }

            SearchText = string.Empty;
        }

        var index = _historySource.IndexOfSha(sha);
        CloseBlame();
        FileHistory.Close();
        IsChangesView = false;
        var isLoading = _runningHistoryLoad is not null;
        var forceReveal = includePinnedRevision && (index < 0 || isLoading);
        if (!reusesRunningPin && HistoryReveal.NeedsLoad(index >= 0, ShowAllBranches, isLoading, force: forceReveal))
        {
            ShowAllBranches = true;
            var revealed = await LoadHistoryAsync(sha, jumpGeneration, includePinnedRevision ? sha : null);
            if (jumpGeneration != _jumpGeneration || _historySource is null)
            {
                return;
            }

            if (revealed && (!includePinnedRevision || CommitDetails.SelectedCommit?.Sha == sha))
            {
                return;
            }
        }

        if (reusesRunningPin || HasActiveFilter)
        {
            await WaitForHistoryAndFilterReadyAsync();
            if (jumpGeneration != _jumpGeneration || _historySource is null)
            {
                return;
            }

            index = _historySource.IndexOfSha(sha);
            if (index >= 0 && !MatchesActiveFilter(index))
            {
                await ClearHistoryFilterAsync();
                if (jumpGeneration != _jumpGeneration)
                {
                    return;
                }
            }
        }

        var row = DisplayedRowForSha(sha);
        if (row is not null)
        {
            CommitDetails.SelectedCommit = row;
            if (_pendingPinnedRevealWasLoaded)
            {
                FulfillPendingPinnedReveal(sha, jumpGeneration);
            }
        }
    }

    private void FulfillPendingPinnedReveal(string? sha, int? generation)
    {
        if (sha is not null
            && generation is { } expected
            && string.Equals(_pendingPinnedRevealSha, sha, StringComparison.Ordinal)
            && _pendingPinnedRevealGeneration == expected)
        {
            ClearPendingPinnedReveal();
        }
    }

    private void CompletePinnedRevealFromSource(
        HistoryItemsSource source,
        string? sha,
        int? generation,
        CancellationToken token)
    {
        if (token.IsCancellationRequested
            || sha is null
            || generation != _pendingPinnedRevealGeneration
            || sha != _pendingPinnedRevealSha
            || source.IndexOfSha(sha) < 0)
        {
            return;
        }

        _pendingPinnedRevealWasLoaded = true;
        if (CommitDetails.SelectedCommit?.Sha == sha)
        {
            FulfillPendingPinnedReveal(sha, generation);
        }
    }

    private void ClearPendingPinnedReveal()
    {
        _pendingPinnedRevealSha = null;
        _pendingPinnedRevealGeneration = 0;
        _pendingPinnedRevealWasLoaded = false;
    }

    private void OnCommitManuallySelected() => SupersedePendingPinnedReveal();

    private void SupersedePendingPinnedReveal()
    {
        if (_pendingPinnedRevealSha is null)
        {
            return;
        }

        ClearPendingPinnedReveal();
        _jumpGeneration++;
    }

    private async Task WaitForHistoryAndFilterReadyAsync()
    {
        while (true)
        {
            if (_runningHistoryLoad is { } load)
            {
                await load.Completion.Task;
                continue;
            }

            if (_filterAwaitingApply)
            {
                await WaitForFilterScanAsync();
                continue;
            }

            break;
        }
    }

    private sealed class RunningHistoryLoad(int? pinnedRevealGeneration, CancellationToken token)
    {
        public int? PinnedRevealGeneration { get; } = pinnedRevealGeneration;
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task WaitForHistoryBatchGateAsync(int batchNumber, CancellationToken token)
    {
        if (HistoryBatchGateForTests is { } gate)
        {
            await gate(batchNumber, token).ConfigureAwait(false);
        }
    }

    public void CancelHistoryLoad()
    {
        CancelAndDispose(ref _historyCancellation);
        CommitDetails.CancelDetails();
        CancelEligibilityCheck();
        CommitDetails.CancelFileDiff();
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

            if (remotes.ExitCode == 0)
            {
                _remoteNames = remotes.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            }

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

    // Null means the read failed. An empty but successful reading is a snapshot with no refs.
    private async Task<RefSnapshot?> TryReadRefsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadRefsSnapshotAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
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
                    Add(reference.TargetSha, new RefBadge($"HEAD -> {reference.Name}", RefBadgeKind.Head));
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
            if (string.IsNullOrEmpty(worktree.HeadSha) || PathText.Same(worktree.Path, currentRepoPath))
            {
                continue;
            }

            var label = worktreeAgents.TryGetValue(NormalizePath(worktree.Path), out var agent) && !string.IsNullOrWhiteSpace(agent)
                ? agent
                : FolderName(worktree.Path);
            Add(worktree.HeadSha, new RefBadge($"worktree · {label}", RefBadgeKind.Worktree));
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
}
