using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RebaseRangeReaderGitTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadDownToAsync_MarksPublishedCommits()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD~2");

        var range = await new RebaseRangeReader(repo.Runner).ReadDownToAsync(repo.RepoPath, Sha(repo, "HEAD~2"), Token);

        Assert.Equal(["Fourth", "Third", "Second"], range.Commits.Select(commit => commit.Subject));
        Assert.Equal([false, false, true], range.Commits.Select(commit => commit.IsPublished));
        Assert.Equal(Sha(repo, "HEAD~3"), range.BaseSha);
    }

    [Fact]
    public async Task ReadDownToAsync_Root_HasNoBase()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);

        var range = await new RebaseRangeReader(repo.Runner).ReadDownToAsync(repo.RepoPath, Sha(repo, "HEAD~3"), Token);

        Assert.Null(range.BaseSha);
        Assert.Equal(4, range.Commits.Count);
    }

    [Fact]
    public async Task ReadDefaultAsync_TakesLocalCommitsOrTheLastOnes()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var reader = new RebaseRangeReader(repo.Runner);
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD~2");
        Assert.Equal(["Fourth", "Third"], (await reader.ReadDefaultAsync(repo.RepoPath, Token)).Commits.Select(commit => commit.Subject));

        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        Assert.Equal(4, (await reader.ReadDefaultAsync(repo.RepoPath, Token)).Commits.Count);
    }

    [Fact]
    public async Task Merge_EndsTheListOrRefuses()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        repo.Run("switch", "-c", "side", "HEAD~1");
        repo.WriteFile("side.txt", "side\n");
        repo.Commit("Side");
        repo.Run("switch", "-");
        repo.Run("merge", "--no-edit", "side");
        var reader = new RebaseRangeReader(repo.Runner);

        Assert.Equal(
            RebaseRangeReader.TooFewCommitsMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadDefaultAsync(repo.RepoPath, Token))).Message);
        Assert.Equal(
            RebaseRangeReader.MergeMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadDownToAsync(repo.RepoPath, Sha(repo, "HEAD~3"), Token))).Message);

        foreach (var name in new[] { "After one", "After two" })
        {
            repo.WriteFile("after.txt", name);
            repo.Commit(name);
        }

        Assert.Equal(["After two", "After one"], (await reader.ReadDefaultAsync(repo.RepoPath, Token)).Commits.Select(commit => commit.Subject));
    }

    [Fact]
    public async Task ShallowClone_NeverOffersTheCutOffCommit()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var reader = new RebaseRangeReader(repo.Runner);
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "shallow"), Sha(repo, "HEAD~2") + "\n");

        var range = await reader.ReadDefaultAsync(repo.RepoPath, Token);

        Assert.Equal(["Fourth", "Third"], range.Commits.Select(commit => commit.Subject));
        Assert.Equal(Sha(repo, "HEAD~2"), range.BaseSha);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadDownToAsync(repo.RepoPath, Sha(repo, "HEAD~2"), Token));
    }

    private static string Sha(TempRepo repo, string revision) => repo.Run("rev-parse", revision).StandardOutput.Trim();
}
