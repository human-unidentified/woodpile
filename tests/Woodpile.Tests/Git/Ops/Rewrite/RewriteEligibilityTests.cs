using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteEligibilityTests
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

        var firstEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, first, TestContext.Current.CancellationToken);
        var secondEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, second, TestContext.Current.CancellationToken);
        var thirdEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, third, TestContext.Current.CancellationToken);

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

        var published = await operations.CheckEligibilityAsync(repo.RepoPath, first, TestContext.Current.CancellationToken);
        var local = await operations.CheckEligibilityAsync(repo.RepoPath, Head(repo), TestContext.Current.CancellationToken);

        Assert.False(published.CanRewrite);
        Assert.Equal("Already pushed to a remote. Reword, Fixup and Drop are unavailable.", published.Reason);
        Assert.True(local.CanRewrite);
    }

    [Fact]
    public async Task Fixup_WhenParentIsPublished_IsBlocked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);
        repo.Run("update-ref", "refs/remotes/origin/main", first);
        var operations = new RewriteOps(repo.Runner);

        var blocked = await operations.ReadHistoryEditBlockAsync(repo.RepoPath, second, RewriteAction.Fixup, TestContext.Current.CancellationToken);
        var reword = await operations.ReadHistoryEditBlockAsync(repo.RepoPath, second, RewriteAction.Reword, TestContext.Current.CancellationToken);

        Assert.Equal("The previous commit is already pushed to a remote. Fixup is unavailable.", blocked);
        Assert.Null(reword);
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

        var otherBranch = await operations.CheckEligibilityAsync(repo.RepoPath, sideSha, TestContext.Current.CancellationToken);
        var beforeMerge = await operations.CheckEligibilityAsync(repo.RepoPath, baseSha, TestContext.Current.CancellationToken);
        var afterMerge = await operations.CheckEligibilityAsync(repo.RepoPath, afterSha, TestContext.Current.CancellationToken);

        Assert.False(otherBranch.CanRewrite);
        Assert.False(beforeMerge.CanRewrite);
        Assert.Contains("merge", beforeMerge.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(afterMerge.CanRewrite);
    }

    [Fact]
    public async Task CheckEligibility_UsesABoundedMergeQuery()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var log = new MemoryCommandLog();
        var operations = new RewriteOps(new GitRunner(repo.Runner.ExecutablePath, log));

        var eligibility = await operations.CheckEligibilityAsync(repo.RepoPath, first, TestContext.Current.CancellationToken);

        Assert.True(eligibility.CanRewrite);
        var mergeQuery = Assert.Single(log.Entries, entry => entry.Arguments.Contains("--merges"));
        Assert.Contains("--max-count=1", mergeQuery.Arguments);
        Assert.Contains($"{first}..HEAD", mergeQuery.Arguments);
    }
}
