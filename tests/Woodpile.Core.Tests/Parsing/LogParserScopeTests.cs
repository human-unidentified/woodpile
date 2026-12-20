using Woodpile.Core.Model;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Parsing;

public sealed class LogParserScopeTests
{
    private static async Task<List<Commit>> ReadAsync(TempRepo repo, params string[] revisions)
    {
        var parser = new LogParser(repo.Runner);
        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(
            repo.RepoPath,
            HistoryScope.ForRevisions(revisions)))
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
}
