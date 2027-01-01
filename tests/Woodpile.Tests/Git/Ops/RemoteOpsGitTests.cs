using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemoteOpsGitTests
{
    [Fact]
    public async Task ListAsync_PartialClone_ReturnsTheRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.invalid/repo.git");
        repo.Run("config", "remote.origin.promisor", "true");
        repo.Run("config", "remote.origin.partialclonefilter", "blob:none");
        repo.Run("remote", "add", "fork", "https://example.invalid/fork.git");

        var remotes = await new RemoteOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal(
            [("fork", "https://example.invalid/fork.git"), ("origin", "https://example.invalid/repo.git")],
            remotes);
    }

    [Fact]
    public async Task FetchAsync_CancelWhileRunning_KillsGit()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("config", "remote.origin.uploadpack", ": > .git/pack-started; while [ -f .git/pack-started ]; do sleep 0.05; done; git-upload-pack");
            var started = Path.Combine(repo.RepoPath, ".git", "pack-started");
            using var cancellation = new CancellationTokenSource();

            var fetch = new RemoteOps(repo.Runner).FetchAsync(repo.RepoPath, cancellationToken: cancellation.Token);
            while (!File.Exists(started))
            {
                Assert.False(fetch.IsCompleted, "The fetch ended before the remote command started.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellPidProbe.WaitForEndAsync(fetch));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task FastForwardAsync_UpdatesNonCurrentBranchWithoutCheckout()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature");
            repo.Checkout("feature");
            repo.WriteFile("feature.txt", "remote");
            repo.Commit("Remote feature change");
            repo.Run("push", "--quiet", "origin", "feature");
            var remoteSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            repo.Run("reset", "--hard", "HEAD~1");
            repo.Checkout("main");

            await new RemoteOps(repo.Runner).FastForwardAsync(repo.RepoPath, "origin", "feature", "feature", cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(remoteSha, repo.Run("rev-parse", "feature").StandardOutput.Trim());
            Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task FastForwardAsync_WhenNotFastForward_ThrowsGitException()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature");
            repo.Checkout("feature");
            repo.WriteFile("feature.txt", "remote");
            repo.Commit("Remote feature change");
            repo.Run("push", "--quiet", "origin", "feature");
            repo.Run("reset", "--hard", "HEAD~1");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local feature change");
            repo.Checkout("main");

            await Assert.ThrowsAsync<GitException>(() =>
                new RemoteOps(repo.Runner).FastForwardAsync(repo.RepoPath, "origin", "feature", "feature", cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_ReadsOriginOrFirstRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.com/team/repo.git");
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("https://example.com/team/repo.git", url);
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_NoRemotes_ReturnsNull()
    {
        using var repo = new TempRepo();
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(url);
    }

    [Fact]
    public async Task MergeAsync_MergesRemoteTrackingBranch()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature");
            repo.Checkout("feature");
            repo.WriteFile("feature.txt", "feature");
            repo.Commit("Feature commit");
            repo.Run("push", "--quiet", "origin", "feature");
            var featureSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            repo.Checkout("main");
            repo.Run("branch", "-D", "feature");
            repo.Run("fetch", "--quiet", "origin");

            var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "origin/feature", cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
            Assert.Equal(featureSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchWithOptionsAsync_Prune_RemovesRemoteTrackingRefOfDeletedBranch(bool prune)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.Branch("topic");
            other.Run("push", "--quiet", "origin", "topic");
            repo.Run("fetch", "--quiet", "origin");
            Assert.Equal(0, repo.Run("rev-parse", "--verify", "--quiet", "refs/remotes/origin/topic").ExitCode);
            other.Run("push", "--quiet", "origin", "--delete", "topic");

            await new RemoteOps(repo.Runner).FetchWithOptionsAsync(repo.RepoPath, new FetchOptions(Prune: prune, Tags: false, RemoteName: "origin", AllRemotes: false), cancellationToken: TestContext.Current.CancellationToken);

            var trackingRefs = repo.Run("for-each-ref", "--format=%(refname)", "refs/remotes/origin/topic").StandardOutput;
            Assert.Equal(!prune, trackingRefs.Contains("refs/remotes/origin/topic", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
