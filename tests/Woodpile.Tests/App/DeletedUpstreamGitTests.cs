using Woodpile.App.ViewModels;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class DeletedUpstreamGitTests
{
    [Fact]
    public async Task UpstreamPrunedAfterADeleteOnTheRemote_IsDeleted()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var remote = RemoteTestHelpers.CreateBareRemote(repo);
        try
        {
            RemoteTestHelpers.SeedRemote(repo, other, remote);
            repo.Run("checkout", "--quiet", "-b", "topic");
            repo.Run("push", "--quiet", "-u", "origin", "topic");
            Assert.False(await IsDeletedAsync());

            other.Run("push", "--quiet", "origin", "--delete", "topic");
            repo.Run("fetch", "--quiet", "--prune");

            Assert.True(await IsDeletedAsync());
        }
        finally
        {
            RemoteTestHelpers.DeleteDirectory(remote);
        }

        Task<bool> IsDeletedAsync() => DeletedUpstreamGitTests.IsDeletedAsync(repo, repo.RepoPath, "topic");
    }

    [Fact]
    public async Task FirstCommitInACloneOfAnEmptyRemote_IsNotDeleted()
    {
        using var repo = new TempRepo();
        var remote = RemoteTestHelpers.CreateBareRemote(repo);
        var clone = Path.Combine(repo.RepoPath, "clone");
        try
        {
            repo.Run("-C", remote, "symbolic-ref", "HEAD", "refs/heads/main");
            repo.Run("clone", "--quiet", remote, clone);
            repo.Run("-C", clone, "-c", "user.name=T", "-c", "user.email=t@example.invalid", "commit", "--quiet", "--allow-empty", "-m", "First");

            Assert.False(await IsDeletedAsync(repo, clone, "main"));
        }
        finally
        {
            RemoteTestHelpers.DeleteDirectory(remote);
        }
    }

    private static async Task<bool> IsDeletedAsync(TempRepo repo, string path, string branch)
    {
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(path);
        Assert.Equal("origin/" + branch, status.Upstream);
        return DeletedUpstream.Is(await new RefParser(repo.Runner).ReadRefsAsync(path), branch, status.Upstream!);
    }
}
