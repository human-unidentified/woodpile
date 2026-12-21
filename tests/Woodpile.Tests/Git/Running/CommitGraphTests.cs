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

    [Fact]
    public void HasChangedPathFilters_NoGraph_IsFalse()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void HasChangedPathFilters_SingleFile_ReportsFilters()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        repo.Run("commit-graph", "write", "--reachable");
        Assert.True(CommitGraph.Exists(repo.RepoPath));
        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void HasChangedPathFilters_Chain_ReportsFilters()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First");
        repo.Run("commit-graph", "write", "--reachable", "--split");
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second");
        repo.Run("commit-graph", "write", "--reachable", "--split=no-merge");
        var chain = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graphs", "commit-graph-chain");
        Assert.True(File.Exists(chain));
        Assert.True(File.ReadAllLines(chain).Length >= 2);
        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
        repo.WriteFile("file.txt", "three");
        repo.Commit("Third");
        repo.Run("commit-graph", "write", "--reachable", "--split=no-merge");
        Assert.True(File.ReadAllLines(chain).Length >= 2);

        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void HasChangedPathFilters_CorruptFile_IsFalse()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var infoDir = Path.Combine(repo.RepoPath, ".git", "objects", "info");
        File.WriteAllBytes(Path.Combine(infoDir, "commit-graph"), [1, 2, 3]);

        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }
}
