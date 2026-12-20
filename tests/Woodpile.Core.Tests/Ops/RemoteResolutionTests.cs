using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RemoteResolutionTests
{
    [Fact]
    public async Task PushAsync_FirstPush_UsesRemoteWhenOriginIsRenamed()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "one");
            repo.Commit("First commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("remote", "rename", "origin", "upstream");

            await new RemoteOps(repo.Runner).PushAsync(repo.RepoPath, branchName: "main", upstream: null);

            var pushed = await repo.Runner.RunAsync(
                barePath,
                ["rev-parse", "--verify", "refs/heads/main"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false });
            Assert.Equal(0, pushed.ExitCode);
            Assert.Equal("upstream/main", repo.Run("rev-parse", "--abbrev-ref", "main@{u}").StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PushAsync_FirstPush_UsesPreferredRemote()
    {
        using var repo = new TempRepo();
        var firstBarePath = CreateBareRemote(repo);
        var preferredBarePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "one");
            repo.Commit("First commit");
            repo.Run("remote", "add", "alpha", firstBarePath);
            repo.Run("remote", "add", "upstream", preferredBarePath);

            await new RemoteOps(repo.Runner).PushAsync(
                repo.RepoPath,
                branchName: "main",
                upstream: null,
                preferredRemote: "upstream");

            var preferredPushed = await repo.Runner.RunAsync(
                preferredBarePath,
                ["rev-parse", "--verify", "refs/heads/main"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false });
            var firstPushed = await repo.Runner.RunAsync(
                firstBarePath,
                ["rev-parse", "--verify", "refs/heads/main"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false });
            Assert.Equal(0, preferredPushed.ExitCode);
            Assert.NotEqual(0, firstPushed.ExitCode);
        }
        finally
        {
            DeleteDirectory(firstBarePath);
            DeleteDirectory(preferredBarePath);
        }
    }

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

            await tagOps.DeleteRemoteAsync(repo.RepoPath, remote!, "v1.0");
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

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }
}
