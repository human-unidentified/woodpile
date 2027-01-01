using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class ProbeExitCodeGitTests
{
    [Fact]
    public async Task Probes_LogNoError()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.Run("checkout", "--quiet", "--orphan", "unrelated");
        repo.Run("commit", "--allow-empty", "--quiet", "-m", "Unrelated");
        var other = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "main");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "--detach");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);

        Assert.False(await new BranchOps(runner).IsValidNameAsync(repo.RepoPath, "bad..name", TestContext.Current.CancellationToken));
        Assert.False(await new TagOps(runner).IsValidNameAsync(repo.RepoPath, "bad..name", TestContext.Current.CancellationToken));
        Assert.Null(await new BranchCompareOps(runner).ReadMergeBaseAsync(repo.RepoPath, head, other, TestContext.Current.CancellationToken));
        Assert.False((await new RewriteOps(runner).CheckEligibilityAsync(repo.RepoPath, other, TestContext.Current.CancellationToken)).CanRewrite);

        Assert.Contains(log.Entries, entry => entry.ExitCode != 0);
        Assert.DoesNotContain(log.Entries, entry => entry.ExitCode != 0 && !entry.IsNormalExit);
    }
}
