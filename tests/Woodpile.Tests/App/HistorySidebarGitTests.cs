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

    private void CommitInitial()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Initial");
    }
}
