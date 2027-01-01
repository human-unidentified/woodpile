using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BrokenRepositoryReadGitTests
{
    [Theory]
    [InlineData("remotes")]
    [InlineData("default remote")]
    [InlineData("branches on the remote")]
    [InlineData("backups")]
    [InlineData("already pushed")]
    [InlineData("refs")]
    [InlineData("worktrees")]
    [InlineData("stashes")]
    public async Task ReadOfABrokenRepository_Throws(string read)
    {
        using var repo = await CreateBrokenAsync();

        await Assert.ThrowsAsync<GitException>(() => ReadAsync(repo.Repo, repo.Session, read));
    }

    [Fact]
    public async Task SearchInABrokenRepository_ReportsTheStop()
    {
        using var repo = await CreateBrokenAsync();
        var lines = repo.Repo.Runner.StreamAsync(repo.Repo.RepoPath, ["log", "--format=%H"], '\n', cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await CommitSearch.ReadAsync(lines, _ => 0, _ => Task.CompletedTask));
    }

    [Fact]
    public async Task Remotes_AreListedByNameWithTheFetchUrl()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.invalid/a.git");
        repo.Run("remote", "add", "fork", "https://example.invalid/b.git");
        repo.Run("remote", "set-url", "--push", "origin", "https://example.invalid/push.git");

        Assert.Equal(
            [("fork", "https://example.invalid/b.git"), ("origin", "https://example.invalid/a.git")],
            await new RemoteOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    private static Task ReadAsync(TempRepo repo, RepoSession session, string read) => read switch
    {
        "remotes" => new RemoteOps(repo.Runner).ListAsync(repo.RepoPath),
        "default remote" => new RemoteOps(repo.Runner).ResolveRemoteAsync(repo.RepoPath),
        "branches on the remote" => new RemoteOps(repo.Runner).ListRemoteHeadsAsync(repo.RepoPath, "origin"),
        "backups" => new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath),
        "already pushed" => new CommitOps(repo.Runner).IsHeadOnRemoteAsync(repo.RepoPath),
        "refs" => session.ReadRefsAsync(),
        "worktrees" => session.ReadWorktreesAsync(),
        "stashes" => new StashOps(repo.Runner).ListAsync(repo.RepoPath),
        _ => throw new ArgumentOutOfRangeException(nameof(read), read, null),
    };

    private static async Task<BrokenRepo> CreateBrokenAsync()
    {
        var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("First");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "config"), "[broken\n");
        return new BrokenRepo(repo, session);
    }

    private sealed record BrokenRepo(TempRepo Repo, RepoSession Session) : IDisposable
    {
        public void Dispose() => Repo.Dispose();
    }
}
