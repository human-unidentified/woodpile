using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RepositoryHealthOpsTests
{
    [Fact]
    public async Task ReadAsync_ReportsMissingAndPresentSettings()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.Run("config", "--local", "core.fsmonitor", "false");
        repo.Run("config", "--local", "core.untrackedCache", "false");
        var operations = new RepositoryHealthOps(repo.Runner);

        var missing = await operations.ReadAsync(repo.RepoPath);

        Assert.False(missing.FsmonitorEnabled);
        Assert.False(missing.UntrackedCacheEnabled);
        Assert.False(missing.HasCommitGraph);

        repo.Run("config", "--local", "core.fsmonitor", "true");
        repo.Run("config", "--local", "core.untrackedCache", "keep");
        repo.Run("commit-graph", "write", "--reachable");

        var present = await operations.ReadAsync(repo.RepoPath);

        Assert.True(present.FsmonitorEnabled);
        Assert.True(present.UntrackedCacheEnabled);
        Assert.True(present.HasCommitGraph);
    }

    [Fact]
    public async Task OptimizeAsync_CreatesCommitGraphAndEnablesCaches()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.Run("config", "--local", "core.fsmonitor", "false");
        repo.Run("config", "--local", "core.untrackedCache", "false");
        var commonDir = Path.Combine(repo.RepoPath, ".git");
        var operations = new RepositoryHealthOps(repo.Runner);

        var result = await operations.OptimizeAsync(
            repo.RepoPath,
            allowFsmonitor: false,
            statusBeforeMs: 650);

        Assert.True(result.Health.HasCommitGraph);
        Assert.True(result.Health.UntrackedCacheEnabled);
        Assert.False(result.Health.FsmonitorEnabled);
        Assert.False(result.FsmonitorReverted);
        Assert.Equal(650, result.StatusBeforeMs);
        Assert.True(result.StatusAfterMs >= 0);
        Assert.Equal("true", repo.Run("config", "--local", "--get", "core.untrackedCache").StandardOutput.Trim());
        Assert.Equal("true", repo.Run("config", "--local", "--get", "fetch.writeCommitGraph").StandardOutput.Trim());
        Assert.False(repo.Run("config", "--local", "--get", "core.fsmonitor").StandardOutput.Trim() == "true");
        var commitGraph = Path.Combine(commonDir, "objects", "info", "commit-graph");
        var commitGraphDir = Path.Combine(commonDir, "objects", "info", "commit-graphs");
        Assert.True(File.Exists(commitGraph) || Directory.Exists(commitGraphDir));
    }

    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(100, 100, true)]
    [InlineData(100, 101, false)]
    [InlineData(0, 0, true)]
    public void ShouldKeepFsmonitor_KeepsItUnlessStatusGotSlower(long before, long after, bool expected)
    {
        Assert.Equal(expected, RepositoryHealthOps.ShouldKeepFsmonitor(before, after));
    }

    [Fact]
    public async Task OptimizeAsync_WithFsmonitor_AppliesTheKeepOrRestoreDecision()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.Run("config", "--local", "core.fsmonitor", "false");
        repo.Run("config", "--local", "core.untrackedCache", "false");
        var operations = new RepositoryHealthOps(repo.Runner);

        var result = await operations.OptimizeAsync(
            repo.RepoPath,
            allowFsmonitor: true,
            statusBeforeMs: 650);

        var keep = RepositoryHealthOps.ShouldKeepFsmonitor(result.FsmonitorBeforeMs, result.FsmonitorAfterMs);
        Assert.Equal(!keep, result.FsmonitorReverted);
        Assert.Equal(keep, result.Health.FsmonitorEnabled);
        Assert.Equal(keep ? "true" : "false", repo.Run("config", "--local", "--get", "core.fsmonitor").StandardOutput.Trim());
    }
}
