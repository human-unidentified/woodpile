using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RepositoryHealthOpsGitTests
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
        Assert.False(present.HasChangedPathFilters);
    }

    [Fact]
    public async Task ReadAsync_WithKeysThatAreNotSet_LogsNoError()
    {
        using var repo = new TempRepo();
        var log = new ErrorLog();

        await new RepositoryHealthOps(new GitRunner(repo.Runner.ExecutablePath, log)).ReadAsync(repo.RepoPath);

        Assert.Empty(log.Errors);
    }

    private sealed class ErrorLog : ICommandLog
    {
        public List<string> Errors { get; } = [];

        public void Log(CommandLogEntry entry)
        {
            if (entry.ExitCode != 0 && !entry.IsNormalExit)
            {
                Errors.Add(string.Join(' ', entry.Arguments));
            }
        }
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

    [Fact]
    public async Task OptimizeAsync_GraphWithoutFilters_WritesFiltersAndKeepsRefsIndexAndTree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        repo.WriteFile("staged.txt", "staged");
        repo.Run("add", "staged.txt");
        repo.Run("commit-graph", "write", "--reachable");
        var operations = new RepositoryHealthOps(repo.Runner);
        Assert.False((await operations.ReadAsync(repo.RepoPath)).HasChangedPathFilters);
        var refsBefore = repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput;
        var statusBefore = repo.Run("status", "--porcelain=v2").StandardOutput;
        var indexBefore = repo.Run("ls-files", "--stage").StandardOutput;

        var result = await operations.OptimizeAsync(repo.RepoPath, allowFsmonitor: false, statusBeforeMs: 0);

        Assert.True(result.Health.HasChangedPathFilters);
        Assert.Equal(refsBefore, repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput);
        Assert.Equal(statusBefore, repo.Run("status", "--porcelain=v2").StandardOutput);
        Assert.Equal(indexBefore, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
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
