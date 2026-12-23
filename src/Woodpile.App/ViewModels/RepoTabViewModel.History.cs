using Avalonia.Threading;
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

    public async Task LoadHistoryAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _historyCancellation);
        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        _historyVersion = (_lastRefsOutput, HeadSha);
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
            var refsSnapshot = await refsTask.ConfigureAwait(false);
            var refs = refsSnapshot.Refs;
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
                    selectedSha = SelectedCommit?.Sha ?? _shaToReselect;
                    _shaToReselect = selectedSha;
                    _historySource = source;
                    _historyVersion = (refsSnapshot.RawOutput, head is { IsDetached: true } ? head.Sha ?? string.Empty : string.Empty);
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
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    _shaToReselect = null;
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
                    HistorySummary = UiErrors.Failed("Could not load the history. Try again.", exception);
                }
            });
        }
        catch (Exception exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistorySummary = UiErrors.Failed("Could not load the history. Try again.", exception);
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
        CloseBlame();
        CloseFileHistory();
        IsChangesView = false;
        if (HistoryReveal.NeedsAllBranches(index >= 0, ShowAllBranches))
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

    private async Task<RefSnapshot> TryReadRefsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadRefsSnapshotAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return new RefSnapshot(string.Empty, []);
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
