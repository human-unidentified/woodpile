using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemotePullTests
{
    [Theory]
    [InlineData(true, "--rebase", "--no-rebase")]
    [InlineData(false, "--no-rebase", "--rebase")]
    public async Task PullWithOptionsAsync_PassesExplicitStrategyFlag(bool rebase, string expected, string unexpected)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-pullbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"]);
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            var log = new MemoryCommandLog();
            var runner = new GitRunner(repo.Runner.ExecutablePath, log);

            await new RemoteOps(runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", Rebase: rebase));

            var entry = log.Entries.Last(logEntry => logEntry.Arguments.Contains("pull"));
            Assert.Contains(expected, entry.Arguments);
            Assert.DoesNotContain(unexpected, entry.Arguments);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_AddsFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-pullbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"]);
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            var log = new MemoryCommandLog();
            var runner = new GitRunner(repo.Runner.ExecutablePath, log);

            await new RemoteOps(runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true));

            var entry = log.Entries.Last(logEntry => logEntry.Arguments.Contains("pull"));
            Assert.Contains("--ff-only", entry.Arguments);
            Assert.DoesNotContain("--rebase", entry.Arguments);
            Assert.DoesNotContain("--no-commit", entry.Arguments);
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
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            var remoteSha = other.Run("rev-parse", "HEAD").StandardOutput.Trim();

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true));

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
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");
            var localSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await Assert.ThrowsAsync<GitException>(() => new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true)));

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
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local");
            repo.Commit("Local change");

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main"));

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(RepoState.Merging, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
