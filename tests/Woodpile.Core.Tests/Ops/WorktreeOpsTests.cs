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
}
