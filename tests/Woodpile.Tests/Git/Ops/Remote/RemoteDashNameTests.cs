using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemoteDashNameTests
{
    private const string Remote = "-x";

    private static (string BarePath, RemoteOps Ops) Setup(TempRepo repo)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base commit");
        var barePath = CreateBareRemote();
        repo.Run("config", "remote.-x.url", barePath);
        repo.Run("config", "remote.-x.fetch", "+refs/heads/*:refs/remotes/-x/*");
        repo.Run("push", "--quiet", "--end-of-options", Remote, "main");
        return (barePath, new RemoteOps(repo.Runner));
    }

    [Fact]
    public async Task PullWithOptionsAsync_RemoteNamedWithDash_IsRefused()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                ops.PullWithOptionsAsync(repo.RepoPath, new PullOptions(Remote, "main", FastForwardOnly: true), cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task FetchWithOptionsAsync_RemoteNamedWithDash_Succeeds()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            repo.Run("update-ref", "-d", "refs/remotes/-x/main");
            await ops.FetchWithOptionsAsync(repo.RepoPath, new FetchOptions(AllRemotes: false, RemoteName: Remote), cancellationToken: TestContext.Current.CancellationToken);
            repo.Run("rev-parse", "--verify", "--quiet", "refs/remotes/-x/main");
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PushWithOptionsAsync_RemoteNamedWithDash_Succeeds()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            await ops.PushWithOptionsAsync(repo.RepoPath, new PushOptions(Remote, "main", "other"), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Contains("other", await ops.ListRemoteHeadsAsync(repo.RepoPath, Remote, TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task DeleteBranchAsync_RemoteNamedWithDash_Succeeds()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            repo.Run("push", "--quiet", "--end-of-options", Remote, "main:topic");
            await ops.DeleteBranchAsync(repo.RepoPath, Remote, "topic", repo.Run("rev-parse", "main").StandardOutput.Trim(), cancellationToken: TestContext.Current.CancellationToken);
            Assert.DoesNotContain("topic", await ops.ListRemoteHeadsAsync(repo.RepoPath, Remote, TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task FastForwardAsync_RemoteNamedWithDash_Succeeds()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            repo.Run("push", "--quiet", "--end-of-options", Remote, "main:topic");
            await ops.FastForwardAsync(repo.RepoPath, Remote, "topic", "topic", cancellationToken: TestContext.Current.CancellationToken);
            repo.Run("rev-parse", "--verify", "--quiet", "refs/heads/topic");
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_RemoteNamedWithDash_ReturnsUrl()
    {
        using var repo = new TempRepo();
        var (barePath, ops) = Setup(repo);
        try
        {
            Assert.False(string.IsNullOrEmpty(await ops.ReadRemoteUrlAsync(repo.RepoPath, Remote, TestContext.Current.CancellationToken)));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
