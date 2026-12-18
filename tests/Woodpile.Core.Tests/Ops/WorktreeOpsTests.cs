using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class WorktreeOpsTests
{
    [Fact]
    public async Task ListAsync_ReturnsMainAndLinkedWorktrees()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        var linkPath = Path.Combine(repo.RepoPath, ".worktrees", "feature-one");
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        repo.Run("worktree", "add", "--quiet", "-b", "feature/one", linkPath, "HEAD");
        var operations = new WorktreeOps(repo.Runner);

        var worktrees = await operations.ListAsync(repo.RepoPath);

        Assert.Equal(2, worktrees.Count);
        Assert.True(worktrees[0].IsMain);
        Assert.Equal(Path.GetFullPath(repo.RepoPath), Path.GetFullPath(worktrees[0].Path));
        Assert.Equal("main", worktrees[0].Branch);
        Assert.False(worktrees[1].IsMain);
        Assert.Equal(Path.GetFullPath(linkPath), Path.GetFullPath(worktrees[1].Path));
        Assert.Equal("feature/one", worktrees[1].Branch);

        var status = await operations.ReadStatusAsync(linkPath);
        Assert.Equal("feature/one", status.Branch);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task EnsureExcludeAndAdd_CreatesWorktreeAndBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);

        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "feature/demo");
        Assert.Equal(Path.Combine(repo.RepoPath, ".worktrees", "feature-demo"), path);

        Assert.True(await operations.EnsureExcludeAsync(session.CommonDir));
        Assert.False(await operations.EnsureExcludeAsync(session.CommonDir));
        var excludePath = Path.Combine(session.CommonDir, "info", "exclude");
        Assert.Contains("/.worktrees/", File.ReadAllLines(excludePath));

        await operations.AddAsync(repo.RepoPath, "feature/demo", path, "HEAD", existingBranch: false);

        var worktrees = await operations.ListAsync(repo.RepoPath);
        Assert.Equal(2, worktrees.Count);
        var linked = Assert.Single(worktrees, worktree => !worktree.IsMain);
        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(linked.Path));
        Assert.Equal("feature/demo", linked.Branch);
        Assert.True(Directory.Exists(path));

        var branchSha = repo.Run("rev-parse", "--verify", "refs/heads/feature/demo").StandardOutput.Trim();
        Assert.Equal(40, branchSha.Length);
    }

    [Fact]
    public async Task AddAsync_ExistingBranch_ChecksOutBranchInWorktree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("existing");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);
        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "existing");
        await operations.EnsureExcludeAsync(session.CommonDir);

        await operations.AddAsync(repo.RepoPath, "existing", path, basePoint: null, existingBranch: true);

        var status = await operations.ReadStatusAsync(path);
        Assert.Equal("existing", status.Branch);
        var mainStatus = await operations.ReadStatusAsync(repo.RepoPath);
        Assert.Equal("main", mainStatus.Branch);
    }
}
