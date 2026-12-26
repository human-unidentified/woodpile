using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Graph;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Git.Search;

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

    partial void OnHistorySummaryChanged(string value) => OnPropertyChanged(nameof(IsHistoryEmpty));

    partial void OnHistoryItemsChanged(System.Collections.IList? value) => OnPropertyChanged(nameof(IsHistoryEmpty));

    // Survives a reload that is cancelled before it could select the commit again.
    private string? _shaToReselect;

    private bool _isAllBranchesShown;

    private CancellationTokenSource? _runningHistoryLoad;

    // The rows of a running load that the list does not show yet.
    private HistoryItemsSource? _loadingSource;

    private CancellationTokenSource? _historyLabelsCancellation;

    public event Action? HistoryRowsReplacing;

    /// <summary>True: the list scrolls to the selected commit. False: it goes to the given place.</summary>
    public event Action<bool, HistoryPlace?>? HistoryRowsReplaced;

    /// <summary>The selected commit is loaded now. The list marks it and does not scroll.</summary>
    public event Action? HistorySelectionRestored;

    /// <summary>The rows are the same commits with new labels.</summary>
    public event Action? HistoryLabelsUpdated;

    /// <summary>Gives the first commit in a scrolled list, else null.</summary>
    public Func<HistoryPlace?>? FirstVisibleRow { get; set; }

    public Task LoadHistoryAsync() => LoadHistoryAsync(revealSha: null);

    /// <returns>True when the load selected the commit to reveal.</returns>
    private async Task<bool> LoadHistoryAsync(string? revealSha)
    {
        if (_disposed)
        {
            return false;
        }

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

        _runningHistoryLoad = cancellation;

        var historyIndex = new HistoryIndex();
        var isRevealed = false;
        try
        {
            var headTask = TryReadHeadAsync(token);
            var refsTask = TryReadRefsAsync(token);
            var unpushedTask = TryReadUnpushedAsync(token);
            var worktreesTask = TryReadWorktreesAsync(token);
            var head = await headTask.ConfigureAwait(false);
            var refsSnapshot = await refsTask.ConfigureAwait(false);
            IReadOnlyList<RefInfo> refs = refsSnapshot?.Refs ?? [];
            var unpushed = await unpushedTask.ConfigureAwait(false);
            var worktrees = await worktreesTask.ConfigureAwait(false);
            var worktreeAgents = await ReadWorktreeAgentMapAsync(worktrees, token).ConfigureAwait(false);
            var labelsBySha = BuildRefLabels(refs, head, worktrees, RepoPath, worktreeAgents);
            var source = new HistoryItemsSource(historyIndex, head?.Sha, labelsBySha, HistoryColumns, unpushed);
            string? selectedSha = null;
            var showAllBranches = ShowAllBranches;
            var tips = HistoryTips.Create(showAllBranches, refs, head?.Sha, ReadShallowStamp());
            var isShown = true;
            var isSelectionPending = false;
            var maxLane = -1;

            void ShowNewRows()
            {
                isShown = true;
                _historySource = source;
                _loadingSource = null;
                MaxGraphLane = _isAllBranchesShown == showAllBranches ? Math.Max(MaxGraphLane, maxLane) : maxLane;
                _isAllBranchesShown = showAllBranches;
                // The search runs again at the end of the load. Until then its old results stay.
                if (IsSearchActive)
                {
                    return;
                }

                var place = FirstVisibleRow?.Invoke();
                HistoryRowsReplacing?.Invoke();
                try
                {
                    ResetCommitComparison();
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
                var isReveal = revealSha is not null && !isRevealed;
                if (!TrySelect(isReveal ? revealSha : SelectedCommit?.Sha ?? selectedSha))
                {
                    return false;
                }

                isRevealed |= isReveal;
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

                SelectReloadedCommit(row);
                return true;
            }

            void AddRows(List<Commit> commits, List<GraphRow> rows, int rowsMaxLane)
            {
                source.AddBatch(commits, rows);
                maxLane = Math.Max(maxLane, rowsMaxLane);
                if (!isShown)
                {
                    // The search results use the old rows until the search runs again.
                    if (IsSearchActive || !HistoryReloadRule.CanShow(
                        source.IndexOfSha,
                        source.Count,
                        sha => _historySource?.IndexOfSha(sha) ?? -1,
                        revealSha,
                        SelectedCommit?.Sha ?? selectedSha,
                        FirstVisibleRow?.Invoke()?.Sha))
                    {
                        return;
                    }

                    ShowNewRows();
                }
                else if (isSelectionPending && !IsSearchActive && TrySelectCommit())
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
                    HistorySummary = $"{source.Count:N0} commits";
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

                    selectedSha = revealSha ?? SelectedCommit?.Sha ?? _shaToReselect;
                    _shaToReselect = selectedSha;
                    _historyVersion = (refsSnapshot?.RawOutput ?? string.Empty, head is { IsDetached: true } ? head.Sha ?? string.Empty : string.Empty);
                    _historyTips = tips;
                    if (_historySource is { Count: > 0 }
                        && (IsSearchActive || (!IsComparingCommits && ReferenceEquals(HistoryItems, _historySource))))
                    {
                        isShown = false;
                        _loadingSource = source;
                        if (revealSha is not null || (IsSearchActive && (_isAllBranchesShown != showAllBranches || HistoryItems is { Count: 0 })))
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
                    ResetCommitComparison();
                    SelectedCommit = null;
                    MaxGraphLane = -1;
                    HistoryItems = source;
                    HistorySummary = "Loading history...";
                }
            });

            if (!showAllBranches && head?.Sha is null)
            {
                await _ui.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (!isShown)
                    {
                        selectedSha = null;
                        SelectedCommit = null;
                        ShowNewRows();
                    }

                    HistorySummary = "0 commits";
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
                    await _ui.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        AddRows(commitsToAdd, rowsToAdd, maxLaneToAdd);
                    });
                }
            }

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
            }

            if (!token.IsCancellationRequested)
            {
                await _ui.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (!isShown)
                    {
                        ShowNewRows();
                    }

                    MaxGraphLane = maxLane;
                    _shaToReselect = null;
                    if (IsSearchActive)
                    {
                        ScheduleSearch(SearchText);
                        return;
                    }

                    if (isSelectionPending)
                    {
                        // The commit is not in the new history. After a failed reveal the old commit can be there.
                        if (SelectedCommit is null || !TrySelect(SelectedCommit.Sha))
                        {
                            SelectedCommit = null;
                            if (!showAllBranches)
                            {
                                TrySelect(head?.Sha);
                            }
                        }

                        HistorySelectionRestored?.Invoke();
                    }

                    HistorySummary = source.Count == 1 ? "1 commit" : $"{source.Count:N0} commits";
                    if (selectedSha is not null && SelectedCommit is null)
                    {
                        var selectedIndex = source.IndexOfSha(selectedSha);
                        if (selectedIndex >= 0 && selectedIndex < source.Count)
                        {
                            SelectedCommit = source[selectedIndex] as HistoryRow;
                        }
                    }

                    if (SelectedCommit is null && !showAllBranches && head?.Sha is { } headSha)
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
                    _ui.Post(StartPathIndexBuild);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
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
            Interlocked.CompareExchange(ref _runningHistoryLoad, null, cancellation);
        }

        return isRevealed;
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
            var worktrees = await TryReadWorktreesAsync(token).ConfigureAwait(false);
            var worktreeAgents = await ReadWorktreeAgentMapAsync(worktrees, token).ConfigureAwait(false);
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
                if (!IsComparingCommits
                    && SelectedCommit is { } selected
                    && _historySource is { } source
                    && source.IndexOfSha(selected.Sha) is var index and >= 0
                    && source[index] is HistoryRow row)
                {
                    SelectReloadedCommit(row);
                }
            });
        }
        catch (OperationCanceledException)
        {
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
            if (IsSearchActive)
            {
                // The end of the search then shows this commit, not the place from before the search.
                SelectedCommit = null;
                _selectedInSearch = sha;
            }

            SearchText = string.Empty;
        }

        var index = _historySource.IndexOfSha(sha);
        CloseBlame();
        FileHistory.Close();
        IsChangesView = false;
        if (HistoryReveal.NeedsLoad(index >= 0, ShowAllBranches, isLoading: _runningHistoryLoad is not null))
        {
            ShowAllBranches = true;
            if (await LoadHistoryAsync(sha))
            {
                return;
            }

            index = _historySource?.IndexOfSha(sha) ?? -1;
        }

        if (index >= 0 && _historySource is not null && index < _historySource.Count)
        {
            SelectedCommit = _historySource[index] as HistoryRow;
        }
    }

    public void CancelHistoryLoad()
    {
        CancelAndDispose(ref _historyCancellation);
        CancelAndDispose(ref _detailsCancellation);
        CancelEligibilityCheck();
        CancelAndDispose(ref _fileDiffCancellation);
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
            if (string.IsNullOrEmpty(worktree.HeadSha) || PathsEqual(worktree.Path, currentRepoPath))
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
