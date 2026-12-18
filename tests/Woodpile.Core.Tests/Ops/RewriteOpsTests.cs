using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RewriteOpsTests
{
    [Fact]
    public async Task CheckEligibility_LocalLinearCommits_AreRewritableAndRootIsMarked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var third = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var firstEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, first);
        var secondEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, second);
        var thirdEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, third);

        Assert.True(firstEligibility.CanRewrite);
        Assert.True(firstEligibility.IsRoot);
        Assert.True(secondEligibility.CanRewrite);
        Assert.False(secondEligibility.IsRoot);
        Assert.True(thirdEligibility.CanRewrite);
        Assert.False(thirdEligibility.IsRoot);
    }

    [Fact]
    public async Task CheckEligibility_PublishedCommit_IsNotRewritable()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.Run("update-ref", "refs/remotes/origin/main", first);
        var operations = new RewriteOps(repo.Runner);

        var published = await operations.CheckEligibilityAsync(repo.RepoPath, first);
        var local = await operations.CheckEligibilityAsync(repo.RepoPath, Head(repo));

        Assert.False(published.CanRewrite);
        Assert.Contains("remote", published.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(local.CanRewrite);
    }

    [Fact]
    public async Task CheckEligibility_CommitOnOtherBranchOrWithMergeBetween_IsNotRewritable()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Run("switch", "--quiet", "-c", "side");
        repo.WriteFile("side.txt", "side\n");
        repo.Commit("Side");
        var sideSha = Head(repo);
        repo.Checkout("main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        repo.Run("merge", "--quiet", "--no-ff", "--no-edit", "side");
        repo.WriteFile("after.txt", "after\n");
        repo.Commit("After merge");
        var afterSha = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var otherBranch = await operations.CheckEligibilityAsync(repo.RepoPath, sideSha);
        var beforeMerge = await operations.CheckEligibilityAsync(repo.RepoPath, baseSha);
        var afterMerge = await operations.CheckEligibilityAsync(repo.RepoPath, afterSha);

        Assert.False(otherBranch.CanRewrite);
        Assert.False(beforeMerge.CanRewrite);
        Assert.Contains("merge", beforeMerge.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(afterMerge.CanRewrite);
    }

    private static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
