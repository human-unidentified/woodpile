using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Git;
using Woodpile.Core.Graph;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase
{
    private const int BatchSize = 500;

    private CancellationTokenSource? _historyCancellation;
    private CancellationTokenSource? _detailsCancellation;
    private CancellationTokenSource? _fileDiffCancellation;
    private string? _selectedSha;

    public RepoTabViewModel(RepoSession session)
    {
        Session = session;
        var trimmed = session.RepoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        Title = string.IsNullOrEmpty(name) ? session.RepoPath : name;
    }

    public RepoSession Session { get; }

    public string Title { get; }

    public string RepoPath => Session.RepoPath;

    public bool ShowAllBranches { get; private set; }

    public Task SetHistoryScopeAsync(bool showAllBranches)
    {
        ShowAllBranches = showAllBranches;
        return LoadHistoryAsync();
    }

    public ObservableCollection<CommitFileItem> CommitFiles { get; } = [];

    public ObservableCollection<BranchItem> Branches { get; } = [];

    public ObservableCollection<string> RemoteBranches { get; } = [];

    public ObservableCollection<string> Tags { get; } = [];

    public ObservableCollection<string> Worktrees { get; } = [];

    public ObservableCollection<string> Submodules { get; } = [];

    [ObservableProperty]
    private int _changesCount;

    [ObservableProperty]
    private string _branchesHeader = "LOCAL BRANCHES";

    [ObservableProperty]
    private string _remotesHeader = "REMOTES";

    [ObservableProperty]
    private string _tagsHeader = "TAGS";

    [ObservableProperty]
    private string _worktreesHeader = "WORKTREES";

    [ObservableProperty]
    private string _submodulesHeader = "SUBMODULES";

    [ObservableProperty]
    private string _stashHeader = "STASH";

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private string _upstream = string.Empty;

    [ObservableProperty]
    private int _ahead;

    [ObservableProperty]
    private int _behind;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";

    [ObservableProperty]
    private System.Collections.IList? _historyItems;

    [ObservableProperty]
    private string _historySummary = "Loading history...";

    [ObservableProperty]
    private HistoryRow? _selectedCommit;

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

    partial void OnSelectedCommitChanged(HistoryRow? value) => _ = LoadCommitDetailsAsync(value);

    partial void OnSelectedCommitFileChanged(CommitFileItem? value) => _ = LoadFileDiffAsync(value);

    public async Task LoadHistoryAsync()
    {
        _historyCancellation?.Cancel();
        _historyCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        var token = cancellation.Token;

        var store = new CompactCommitStore();
        try
        {
            var headTask = TryReadHeadAsync(token);
            var refsTask = TryReadRefsAsync(token);
            var head = await headTask.ConfigureAwait(false);
            var refs = await refsTask.ConfigureAwait(false);
            var labelsBySha = BuildRefLabels(refs, head);
            var source = new HistoryItemsSource(store, head?.Sha, labelsBySha);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    SelectedCommit = null;
                    HistoryItems = source;
                    HistorySummary = "Loading history...";
                }
            });

            if (!ShowAllBranches && head?.Sha is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() => HistorySummary = "0 commits");
                return;
            }

            var scope = BuildScope(refs, head, ShowAllBranches);
            var layout = new GraphLayout();
            var batchCommits = new List<Commit>(BatchSize);
            var batchRows = new List<GraphRow>(BatchSize);

            await foreach (var commit in Session.ReadHistoryAsync(scope, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                batchCommits.Add(commit);
                batchRows.Add(layout.AddCommit(commit));

                if (batchCommits.Count >= BatchSize)
                {
                    var commitsToAdd = batchCommits;
                    var rowsToAdd = batchRows;
                    batchCommits = new List<Commit>(BatchSize);
                    batchRows = new List<GraphRow>(BatchSize);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        source.AddBatch(commitsToAdd, rowsToAdd);
                        HistorySummary = $"{source.Count:N0} commits";
                    });
                }
            }

            if (batchCommits.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    source.AddBatch(batchCommits, batchRows);
                    HistorySummary = $"{source.Count:N0} commits";
                });
            }

            if (!token.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    HistorySummary = source.Count == 1 ? "1 commit" : $"{source.Count:N0} commits";
                });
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

    public async Task RefreshInfoAsync(CancellationToken cancellationToken = default)
    {
        var status = await Session.ReadStatusAsync(cancellationToken);
        BranchName = status.Branch ?? "detached HEAD";
        Upstream = status.Upstream ?? string.Empty;
        Ahead = status.Ahead;
        Behind = status.Behind;
        ChangesCount = status.Changes.Count;
        ChangesSummary = status.Changes.Count == 1
            ? "1 changed file"
            : $"{status.Changes.Count} changed files";

        var refs = await Session.ReadRefsAsync(cancellationToken);
        Branches.Clear();
        RemoteBranches.Clear();
        Tags.Clear();
        foreach (var reference in refs)
        {
            if (reference.Kind == RefKind.LocalBranch)
            {
                Branches.Add(new BranchItem(
                    reference.Name,
                    reference.IsCurrent || string.Equals(reference.Name, status.Branch, StringComparison.Ordinal)));
            }
            else if (reference.Kind == RefKind.RemoteBranch && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
            {
                RemoteBranches.Add(reference.Name);
            }
            else if (reference.Kind == RefKind.Tag)
            {
                Tags.Add(reference.Name);
            }
        }

        BranchesHeader = $"LOCAL BRANCHES ({Branches.Count})";
        RemotesHeader = $"REMOTES ({RemoteBranches.Count})";
        TagsHeader = $"TAGS ({Tags.Count})";

        try
        {
            var worktrees = await Session.ReadWorktreesAsync(cancellationToken);
            Worktrees.Clear();
            foreach (var worktree in worktrees)
            {
                var name = Path.GetFileName(worktree.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                Worktrees.Add(worktree.IsMain ? $"Main: {worktree.Branch ?? "detached"}" : $"{name}: {worktree.Branch ?? "detached"}");
            }

            WorktreesHeader = $"WORKTREES ({Worktrees.Count})";
        }
        catch (GitException)
        {
        }

        try
        {
            var submodules = await Session.ReadSubmodulesAsync(cancellationToken);
            Submodules.Clear();
            foreach (var submodule in submodules)
            {
                Submodules.Add($"{submodule.Path} ({submodule.State})");
            }

            SubmodulesHeader = $"SUBMODULES ({Submodules.Count})";
        }
        catch (GitException)
        {
        }
    }

    public void CancelHistoryLoad()
    {
        _historyCancellation?.Cancel();
        _historyCancellation?.Dispose();
        _historyCancellation = null;

        _detailsCancellation?.Cancel();
        _detailsCancellation?.Dispose();
        _detailsCancellation = null;

        _fileDiffCancellation?.Cancel();
        _fileDiffCancellation?.Dispose();
        _fileDiffCancellation = null;
    }

    private async Task LoadCommitDetailsAsync(HistoryRow? row)
    {
        _detailsCancellation?.Cancel();
        _detailsCancellation?.Dispose();
        _detailsCancellation = null;
        _selectedSha = row?.Sha;

        CommitFiles.Clear();
        SelectedCommitFile = null;
        DiffLines = null;
        DiffHeader = "Select a file";

        if (row is null)
        {
            CommitSubject = "Select a commit";
            CommitMeta = string.Empty;
            CommitBody = string.Empty;
            return;
        }

        CommitSubject = row.Subject;
        CommitMeta = $"{row.Author}  |  {row.Date}";
        CommitBody = string.Empty;

        var cancellation = new CancellationTokenSource();
        _detailsCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var bodyTask = Session.ReadBodyAsync(row.Sha, token);
            var filesTask = Session.ReadCommitFileChangesAsync(row.Sha, token);
            var body = await bodyTask;
            var files = await filesTask;
            token.ThrowIfCancellationRequested();

            if (body.StartsWith(row.Subject, StringComparison.Ordinal))
            {
                body = body[row.Subject.Length..].TrimStart('\r', '\n');
            }

            CommitBody = body;
            foreach (var change in files)
            {
                CommitFiles.Add(new CommitFileItem(
                    change.Path,
                    $"{StatusLetter(change.Status)}  {change.Path}",
                    change.Status));
            }

            if (CommitFiles.Count > 0)
            {
                SelectedCommitFile = CommitFiles[0];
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

    private async Task LoadFileDiffAsync(CommitFileItem? file)
    {
        _fileDiffCancellation?.Cancel();
        _fileDiffCancellation?.Dispose();
        _fileDiffCancellation = null;

        DiffLines = null;
        var sha = _selectedSha;
        if (file is null || sha is null)
        {
            DiffHeader = "Select a file";
            return;
        }

        DiffHeader = file.Path;
        var cancellation = new CancellationTokenSource();
        _fileDiffCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var files = await Session.ReadCommitDiffAsync(sha, file.Path, token);
            token.ThrowIfCancellationRequested();

            var diffFile = files.FirstOrDefault();
            if (diffFile is null)
            {
                DiffHeader = $"{file.Path} (no diff)";
                DiffLines = [];
                return;
            }

            if (diffFile.IsBinary)
            {
                DiffHeader = $"{file.Path} (binary file)";
                DiffLines = [];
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

    private static HistoryScope BuildScope(IReadOnlyList<RefInfo> refs, HeadInfo? head, bool showAllBranches)
    {
        if (showAllBranches)
        {
            return HistoryScope.AllBranches;
        }

        var revisions = new List<string> { "HEAD" };
        var currentRef = refs.FirstOrDefault(reference =>
            reference.Kind == RefKind.LocalBranch
            && (reference.IsCurrent
                || (head is { IsDetached: false }
                    && string.Equals(reference.Name, head.Branch, StringComparison.Ordinal))));
        if (currentRef?.Upstream is { Length: > 0 } upstream && !revisions.Contains(upstream))
        {
            revisions.Add(upstream);
        }

        foreach (var baseName in new[] { "develop", "main", "master" })
        {
            if (refs.Any(reference => reference.Kind == RefKind.LocalBranch && string.Equals(reference.Name, baseName, StringComparison.Ordinal)))
            {
                if (!revisions.Contains(baseName))
                {
                    revisions.Add(baseName);
                }

                break;
            }
        }

        return HistoryScope.ForRevisions(revisions.ToArray());
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> BuildRefLabels(
        IReadOnlyList<RefInfo> refs,
        HeadInfo? head)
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

        var result = new Dictionary<string, IReadOnlyList<RefBadge>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map)
        {
            result[pair.Key] = pair.Value
                .OrderBy(badge => (int)badge.Kind)
                .ThenBy(badge => badge.Text, StringComparer.OrdinalIgnoreCase)
                .ToArray();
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
