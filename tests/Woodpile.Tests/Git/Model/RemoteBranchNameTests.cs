using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.Git.Model;

public sealed class RemoteBranchNameTests
{
    private static readonly string[] Remotes = ["origin", "team", "team/origin"];

    [Theory]
    [InlineData("origin/main", "origin", "main")]
    [InlineData("origin/a/b", "origin", "a/b")]
    [InlineData("team/main", "team", "main")]
    [InlineData("team/origin/main", "team/origin", "main")]
    [InlineData("team/origin/a/b", "team/origin", "a/b")]
    public void Split_TakesTheLongestConfiguredRemote(string name, string remote, string branch) =>
        Assert.Equal((remote, branch), RemoteBranchName.Split(Remotes, name));

    [Theory]
    [InlineData("other/main")]
    [InlineData("Origin/main")]
    [InlineData("originmain")]
    [InlineData("origin/")]
    [InlineData("origin")]
    [InlineData("main")]
    [InlineData("")]
    public void Split_WithoutAConfiguredRemote_GivesNull(string name) =>
        Assert.Null(RemoteBranchName.Split(Remotes, name));

    [Theory]
    [InlineData("team/origin/a/b", "a/b")]
    [InlineData("foo/main", "main")]
    [InlineData("foo/a/b", "a/b")]
    public void LocalName_WithoutAConfiguredRemote_CutsAtTheFirstSlash(string name, string branch) =>
        Assert.Equal(branch, RemoteBranchName.LocalName(Remotes, name));

    [Fact]
    public void IsRemoteBranch_AcceptsAConfiguredRemoteOrAKnownRef()
    {
        RefInfo[] refs = [new("foo/main", RefKind.RemoteBranch, "a1"), new("bar/main", RefKind.LocalBranch, "a1")];

        Assert.True(RemoteBranchName.IsRemoteBranch(refs, Remotes, "origin/new"));
        Assert.True(RemoteBranchName.IsRemoteBranch(refs, Remotes, "foo/main"));
        Assert.False(RemoteBranchName.IsRemoteBranch(refs, Remotes, "foo/other"));
        Assert.False(RemoteBranchName.IsRemoteBranch(refs, Remotes, "bar/main"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task IsRemoteBranch_AcceptsABranchOfACustomRefspec()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = RemoteTestHelpers.CreateBareRemote();
        try
        {
            RemoteTestHelpers.SeedRemote(repo, other, bare);
            repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/foo/*");
            repo.Run("fetch", "--quiet", "origin");
            var refs = await new RefParser(repo.Runner).ReadRefsAsync(repo.RepoPath, TestContext.Current.CancellationToken);

            Assert.True(RemoteBranchName.IsRemoteBranch(refs, ["origin"], "foo/main"));
            await new BranchOps(repo.Runner).TrackAsync(repo.RepoPath, "main", "foo/main", cancellationToken: TestContext.Current.CancellationToken);
        }
        finally
        {
            RemoteTestHelpers.DeleteDirectory(bare);
        }
    }
}
