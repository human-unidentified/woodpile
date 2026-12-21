using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[Trait("Category", "Integration")]
public sealed class CommitGraphTests
{
    [Fact]
    public void Exists_MainRepository_ReportsCommitGraphState()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        Assert.False(CommitGraph.Exists(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable");

        Assert.True(CommitGraph.Exists(repo.RepoPath));
    }

    [Fact]
    public void Exists_LinkedWorktree_ResolvesCommitGraphFromCommonDir()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable");
        var worktreePath = Path.Combine(repo.RepoPath, ".worktrees", "feature");
        repo.Run("worktree", "add", "--quiet", "-b", "feature", worktreePath);

        Assert.True(CommitGraph.Exists(worktreePath));
    }
}
