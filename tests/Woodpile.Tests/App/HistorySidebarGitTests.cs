using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>The first history load also shows the sidebar branches, from the refs it already read.</summary>
[Trait("Category", "Integration")]
public sealed class HistorySidebarGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private string? _linkedPath;

    public void Dispose()
    {
        _repo.Dispose();
        if (_linkedPath is not null)
        {
            TestDirectory.Delete(_linkedPath);
        }
    }

    [Fact]
    public async Task HistoryLoad_ShowsTheSidebarBranchesFromTheSameRefsReading()
    {
        CommitInitial();
        _repo.Branch("feature/one");
        _repo.Run("tag", "v1");
        _repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");

        using var tab = await TestTab.OpenAsync(_repo, _ui);
        // Only the history load runs here. The info refresh that follows it in the app
        // must not be the one to bring the branches.
        await tab.LoadHistoryAsync();

        Assert.True(tab.HasSidebarRows);
        Assert.Equal(["feature/one", "main"], tab.AllBranches.Select(branch => branch.Name));
        Assert.Equal(2, tab.BranchesCount);
        // The "feature" folder plus the two branch rows.
        Assert.Equal(3, tab.Branches.Count);
        Assert.Contains(
            Enumerable.Range(0, tab.Branches.Count).Select(index => tab.Branches.RowAt(index)),
            row => row is BranchItem { Name: "feature/one", IsCurrent: false });
        Assert.Contains(
            Enumerable.Range(0, tab.Branches.Count).Select(index => tab.Branches.RowAt(index)),
            row => row is BranchItem { Name: "main", IsCurrent: true });
        Assert.Equal(["origin/main"], tab.AllRemoteRefs.Select(remote => remote.Name));
        // The "origin" folder plus the remote branch row.
        Assert.Equal(2, tab.RemoteBranches.Count);
        Assert.Single(tab.Tags);
    }

    [Fact]
    public async Task HistoryLoad_MarksTheBranchCheckedOutInAWorktree()
    {
        CommitInitial();
        _linkedPath = Path.Combine(Path.GetDirectoryName(_repo.RepoPath)!, $"woodpile-linked-{Guid.NewGuid():N}");
        _repo.Run("worktree", "add", "--quiet", _linkedPath, "-b", "linked-branch");

        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.LoadHistoryAsync();

        var branch = Enumerable.Range(0, tab.Branches.Count)
            .Select(index => tab.Branches.RowAt(index))
            .OfType<BranchItem>()
            .Single(row => row.Name == "linked-branch");
        Assert.True(branch.IsInWorktree);
        Assert.Contains("woodpile-linked-", branch.WorktreePath);
    }

    [Fact]
    public async Task RefsRefresh_AfterTheHistoryLoad_StillShowsNewBranches()
    {
        CommitInitial();
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.LoadHistoryAsync();
        Assert.DoesNotContain(tab.AllBranches, branch => branch.Name == "later");

        _repo.Branch("later");

        Assert.True(await tab.RefreshRefsAsync());
        Assert.Contains(tab.AllBranches, branch => branch.Name == "later");
        // The same refs again change nothing.
        Assert.False(await tab.RefreshRefsAsync());
    }

    [Fact]
    public async Task BulkRefsFirst_HistoryLoadShowsSidebarRowsWithTheFirstHistory()
    {
        CommitInitial();
        _repo.Branch("feature/one");

        using var tab = await TestTab.OpenAsync(_repo, _ui);
        // The bulk info refresh applies the refs but shows no sidebar rows until it ends.
        var info = tab.RefreshInfoAsync();
        await WaitForAsync(() => tab.AllBranches.Count > 0, "refs applied by the bulk refresh");

        var history = tab.LoadHistoryAsync();
        await WaitForAsync(() => tab.HistoryItems?.Count > 0, "the first history rows");

        // The history is there before the info refresh ends (its submodule step is still
        // running), so the sidebar rows must already be shown.
        Assert.True(tab.HasSidebarRows);
        Assert.True(tab.Branches.Count > 0);

        await history;
        await info;
    }

    [Fact]
    public async Task FailedRefsRead_DuringHistoryLoad_DoesNotShowEmptySidebarRows()
    {
        CommitInitial();
        _repo.Branch("feature/one");

        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var gitDir = Path.Combine(_repo.RepoPath, ".git");
        var savedGitDir = Path.Combine(
            Path.GetDirectoryName(_repo.RepoPath)!,
            $"woodpile-git-saved-{Guid.NewGuid():N}");
        Directory.Move(gitDir, savedGitDir);
        try
        {
            // Every git read fails now, the refs read included.
            await tab.LoadHistoryAsync();
            Assert.False(tab.HasSidebarRows);
            Assert.Empty(tab.AllBranches);
        }
        finally
        {
            Directory.Move(savedGitDir, gitDir);
        }

        _repo.Branch("later");
        await tab.RefreshRefsAsync();
        Assert.Contains(tab.AllBranches, branch => branch.Name == "later");
        Assert.True(tab.HasSidebarRows);
    }

    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30))
            {
                Assert.Fail($"Timed out waiting for {what}.");
            }

            await Task.Delay(10);
        }
    }

    private void CommitInitial()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Initial");
    }
}
