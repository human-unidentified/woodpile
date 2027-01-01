using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class PublishedCheckGitTests
{
    [Theory]
    [InlineData("no remote", false)]
    [InlineData("only the parent is on a remote", false)]
    [InlineData("tip of another branch", true)]
    [InlineData("below another branch", true)]
    [InlineData("remote with a slash", true)]
    [InlineData("deleted upstream", false)]
    [InlineData("deleted default branch", false)]
    [InlineData("file named HEAD", true)]
    public async Task Head_HasTheSameAnswerAsBranchContains(string state, bool expected)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Parent");
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Head");
        var newer = repo.Run("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "Newer").StandardOutput.Trim();
        switch (state)
        {
            case "only the parent is on a remote":
                repo.Run("update-ref", "refs/remotes/origin/main", "HEAD~1");
                break;
            case "tip of another branch":
                repo.Run("update-ref", "refs/remotes/origin/main", "HEAD~1");
                repo.Run("update-ref", "refs/remotes/origin/other", "HEAD");
                break;
            case "below another branch":
                repo.Run("update-ref", "refs/remotes/origin/other", newer);
                break;
            case "remote with a slash":
                repo.Run("update-ref", "refs/remotes/team/fork/feature/one", newer);
                break;
            case "deleted upstream":
                repo.Run("config", "branch.main.remote", "origin");
                repo.Run("config", "branch.main.merge", "refs/heads/main");
                repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
                repo.Run("update-ref", "-d", "refs/remotes/origin/main");
                break;
            case "deleted default branch":
                repo.Run("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/gone");
                break;
            case "file named HEAD":
                repo.WriteFile("HEAD", "text");
                repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
                break;
        }

        Assert.Equal(expected, repo.Run("branch", "-r", "--contains", "HEAD").StandardOutput.Trim().Length > 0);
        Assert.Equal(expected, await new CommitOps(repo.Runner).IsHeadOnRemoteAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(!expected, (await new RewriteOps(repo.Runner).CheckEligibilityAsync(repo.RepoPath, Head(repo), TestContext.Current.CancellationToken)).CanRewrite);
    }

    [Fact]
    public async Task PublishedCommitWithADateInTheFuture_IsPublished()
    {
        using var repo = new TempRepo();
        await CommitAtAsync(repo, 1_600_000_000);
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        await CommitAtAsync(repo, 1_700_000_000);
        var future = Head(repo);
        for (var i = 1; i <= 10; i++)
        {
            await CommitAtAsync(repo, 1_600_000_000 + i);
        }

        repo.Run("update-ref", "refs/remotes/origin/feature", "HEAD");

        Assert.True(await new PublishedCheck(repo.Runner).IsPublishedAsync(repo.RepoPath, future, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnreadableRemoteBranch_BlocksTheEdit()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "First");
        repo.WriteFile(".git/refs/remotes/origin/main", new string('1', 40) + "\n");

        await Assert.ThrowsAsync<GitException>(() => new CommitOps(repo.Runner).IsHeadOnRemoteAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Null(await new CommitOps(repo.Runner).TryIsHeadOnRemoteAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        var eligibility = await new RewriteOps(repo.Runner).CheckEligibilityAsync(repo.RepoPath, Head(repo), TestContext.Current.CancellationToken);

        Assert.False(eligibility.CanRewrite);
        Assert.Equal("Cannot check if the commit is already published.", eligibility.Reason);
    }

    [Fact]
    public async Task Check_DoesNotWalkTheHistoryForEachRemoteBranch()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "First");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);

        await new CommitOps(runner).IsHeadOnRemoteAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        await new RewriteOps(runner).CheckEligibilityAsync(repo.RepoPath, Head(repo), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("--contains"));
    }

    private static Task CommitAtAsync(TempRepo repo, long seconds) =>
        repo.Runner.RunAsync(
            repo.RepoPath,
            ["commit", "--quiet", "--allow-empty", "-m", "Commit"],
            new GitOptions
            {
                AdditionalEnvironment = new Dictionary<string, string>
                {
                    ["GIT_AUTHOR_DATE"] = $"{seconds} +0000",
                    ["GIT_COMMITTER_DATE"] = $"{seconds} +0000",
                },
            });
}
