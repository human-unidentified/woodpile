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
        var commonDir = Path.Combine(repo.RepoPath, ".git");
        var operations = new RepositoryHealthOps(repo.Runner);

        var missing = await operations.ReadAsync(repo.RepoPath, commonDir);

        Assert.False(missing.FsmonitorEnabled);
        Assert.False(missing.UntrackedCacheEnabled);
        Assert.False(missing.HasCommitGraph);

        repo.Run("config", "--local", "core.fsmonitor", "true");
        repo.Run("config", "--local", "core.untrackedCache", "keep");
        repo.Run("commit-graph", "write", "--reachable");

        var present = await operations.ReadAsync(repo.RepoPath, commonDir);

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
            commonDir,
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

    [Fact]
    public async Task OptimizeAsync_WithFsmonitor_KeepsItOrRestoresPreviousValue()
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
            commonDir,
            allowFsmonitor: true,
            statusBeforeMs: 650);
        var localValue = repo.Run("config", "--local", "--get", "core.fsmonitor").StandardOutput.Trim();

        if (result.FsmonitorReverted)
        {
            Assert.True(result.FsmonitorAfterMs > result.FsmonitorBeforeMs);
            Assert.Equal("false", localValue);
            Assert.False(result.Health.FsmonitorEnabled);
        }
        else
        {
            Assert.True(result.FsmonitorAfterMs <= result.FsmonitorBeforeMs);
            Assert.Equal("true", localValue);
            Assert.True(result.Health.FsmonitorEnabled);
        }
    }
}
