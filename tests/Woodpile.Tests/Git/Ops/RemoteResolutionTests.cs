using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemoteResolutionTests
{
    [Fact]
    public async Task ResolveRemoteAsync_PrefersUpstreamRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "alpha", "https://example.invalid/alpha.git");
        repo.Run("remote", "add", "upstream", "https://example.invalid/upstream.git");

        var remote = await new RemoteOps(repo.Runner).ResolveRemoteAsync(
            repo.RepoPath,
            preferredRemote: "alpha",
            upstream: "upstream/topic");

        Assert.Equal("upstream", remote);
    }

    [Fact]
    public async Task ResolveRemoteAsync_FallsBackToPreferredWhenUpstreamRemoteIsMissing()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "alpha", "https://example.invalid/alpha.git");
        repo.Run("remote", "add", "upstream", "https://example.invalid/upstream.git");

        var remote = await new RemoteOps(repo.Runner).ResolveRemoteAsync(
            repo.RepoPath,
            preferredRemote: "upstream",
            upstream: "missing/topic");

        Assert.Equal("upstream", remote);
    }

    [Fact]
    public async Task ResolveRemoteAsync_UpstreamRemoteHasASlash_TakesTheLongestName()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.invalid/origin.git");
        repo.Run("remote", "add", "team/fork", "https://example.invalid/fork.git");

        var remote = await new RemoteOps(repo.Runner).ResolveRemoteAsync(
            repo.RepoPath,
            preferredRemote: "origin",
            upstream: "team/fork/topic");

        Assert.Equal("team/fork", remote);
    }

    [Fact]
    public async Task ResolveRemoteAsync_FallsBackToFirstRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "zeta", "https://example.invalid/zeta.git");
        repo.Run("remote", "add", "alpha", "https://example.invalid/alpha.git");

        var remote = await new RemoteOps(repo.Runner).ResolveRemoteAsync(
            repo.RepoPath,
            preferredRemote: "origin",
            upstream: "main");

        Assert.Equal("alpha", remote);
    }

    [Fact]
    public async Task ResolveRemoteAsync_NoRemotes_ReturnsNull()
    {
        using var repo = new TempRepo();

        var remote = await new RemoteOps(repo.Runner).ResolveRemoteAsync(repo.RepoPath);

        Assert.Null(remote);
    }

    [Fact]
    public async Task TagPushAndDelete_UseResolvedRemoteAfterRename()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "one");
            repo.Commit("First commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("remote", "rename", "origin", "upstream");
            var remoteOps = new RemoteOps(repo.Runner);
            var tagOps = new TagOps(repo.Runner);
            var remote = await remoteOps.ResolveRemoteAsync(repo.RepoPath, preferredRemote: "origin");
            Assert.Equal("upstream", remote);

            await tagOps.CreateAsync(repo.RepoPath, "v1.0");
            await tagOps.PushAsync(repo.RepoPath, remote!, "v1.0");
            var remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"])).StandardOutput;
            Assert.Contains("v1.0", remoteTags);

            await tagOps.DeleteRemoteAsync(repo.RepoPath, remote!, "v1.0", repo.Run("rev-parse", "v1.0").StandardOutput.Trim());
            remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"])).StandardOutput;
            Assert.DoesNotContain("v1.0", remoteTags);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    private static string CreateBareRemote(TempRepo repo)
    {
        var path = Directory.CreateTempSubdirectory("woodpile-resolve-remote-").FullName;
        repo.Run("init", "--bare", "--quiet", path);
        return path;
    }

    private static void DeleteDirectory(string path) => TestDirectory.Delete(path);
}
