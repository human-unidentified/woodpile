using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class LogParserScopeTests
{
    private static async Task<List<Commit>> ReadAsync(TempRepo repo, params string[] revisions)
    {
        var parser = new LogParser(repo.Runner);
        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(
            repo.RepoPath,
            new HistoryScope(false, revisions)))
        {
            commits.Add(commit);
        }

        return commits;
    }

    [Fact]
    public async Task ReadHistoryAsync_FullBranchRefWithMatchingFolder_ReturnsCommits()
    {
        using var repo = new TempRepo();
        repo.WriteFile("main/file.txt", "content");
        repo.Commit("Add main folder");
        repo.WriteFile("root.txt", "root");
        repo.Commit("Add root file");

        var commits = await ReadAsync(repo, "HEAD", "refs/heads/main");

        Assert.Equal(2, commits.Count);
    }

    [Fact]
    public async Task ReadHistoryAsync_ShortBranchNameWithMatchingFolder_IsNotAmbiguous()
    {
        using var repo = new TempRepo();
        repo.WriteFile("main/file.txt", "content");
        repo.Commit("Add main folder");

        var commits = await ReadAsync(repo, "HEAD", "main");

        var commit = Assert.Single(commits);
        Assert.Equal("Add main folder", commit.Subject);
    }

    [Fact]
    public async Task ReadHistoryAsync_RemoteBranchRefWithMatchingFolder_ReturnsCommits()
    {
        using var repo = new TempRepo();
        repo.WriteFile("main/file.txt", "content");
        repo.Commit("Add main folder");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");

        var commits = await ReadAsync(repo, "HEAD", "refs/remotes/origin/main");

        Assert.Single(commits);
    }

    [Fact]
    public async Task ReadHistoryAsync_AllBranchesWithRevision_IncludesAnUnreachableCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "temp");
        repo.WriteFile("temp.txt", "temp");
        repo.Commit("Unreachable");
        var unreachable = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "--quiet", "main");
        repo.Run("branch", "-D", "temp");

        var parser = new LogParser(repo.Runner);
        var withoutRevision = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(repo.RepoPath, HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            withoutRevision.Add(commit);
        }

        var withRevision = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(repo.RepoPath, HistoryScope.AllBranches.WithRevision(unreachable), TestContext.Current.CancellationToken))
        {
            withRevision.Add(commit);
        }

        Assert.DoesNotContain(withoutRevision, commit => commit.Sha == unreachable);
        Assert.Contains(withRevision, commit => commit.Sha == unreachable && commit.Subject == "Unreachable");
        Assert.Contains(withRevision, commit => commit.Subject == "Base");
    }

    [Fact]
    public async Task ReadHistoryAsync_AllBranches_ExcludesStashAndBackupRefsAndKeepsDetachedHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "stashed");
        repo.Run("stash", "push", "--quiet", "-m", "wip");
        var stashSha = repo.Run("rev-parse", "refs/stash").StandardOutput.Trim();
        repo.WriteFile("backup.txt", "backup");
        repo.Commit("Hidden backup");
        var backupSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("update-ref", "refs/woodpile/backup/x", backupSha);
        repo.Run("reset", "--hard", "--quiet", "HEAD~1");
        repo.Run("checkout", "--quiet", "--detach");
        repo.WriteFile("detached.txt", "detached");
        repo.Commit("Detached commit");

        var parser = new LogParser(repo.Runner);
        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(repo.RepoPath, HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            commits.Add(commit);
        }

        Assert.Contains(commits, commit => commit.Subject == "Detached commit");
        Assert.DoesNotContain(commits, commit => commit.Sha == stashSha);
        Assert.DoesNotContain(commits, commit => commit.Sha == backupSha);
        Assert.DoesNotContain(commits, commit => commit.Subject == "Hidden backup");
    }
}
