using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemotePullTests
{
    [Theory]
    [InlineData(true, "false")]
    [InlineData(false, "true")]
    public async Task PullWithOptionsAsync_ChosenStrategyWinsOverTheConfig(bool rebase, string configured)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");
            repo.Run("config", "pull.rebase", configured);

            await new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", Rebase: rebase), cancellationToken: TestContext.Current.CancellationToken);

            var parents = repo.Run("log", "-1", "--format=%P").StandardOutput.Trim().Split(' ');
            Assert.Equal(rebase ? 1 : 2, parents.Length);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_FastForwardsToRemoteCommit()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            var remoteSha = other.Run("rev-parse", "HEAD").StandardOutput.Trim();

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", FastForwardOnly: true), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(remoteSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            Assert.Equal("remote", File.ReadAllText(Path.Combine(repo.RepoPath, "remote.txt")));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_RejectsDivergedBranch()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");
            var localSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await Assert.ThrowsAsync<GitException>(() => new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", FastForwardOnly: true), cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(localSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            Assert.False(File.Exists(Path.Combine(repo.RepoPath, "remote.txt")));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_Merge_WithConflict_ReturnsExitCodeOneAndMergingState()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local");
            repo.Commit("Local change");

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main"), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(RepoState.Merging, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
