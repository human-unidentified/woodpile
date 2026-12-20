using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RemoteOpsTests
{
    [Theory]
    [InlineData("https://example.com/team/repo.git", "https://example.com/team/repo")]
    [InlineData("https://example.com/team/repo/", "https://example.com/team/repo")]
    [InlineData("git@example.com:team/repo.git", "https://example.com/team/repo")]
    [InlineData("ssh://git@example.com/team/repo.git", "https://example.com/team/repo")]
    [InlineData("not a url", null)]
    public void ToWebUrl_ConvertsRemoteUrls(string input, string? expected)
    {
        Assert.Equal(expected, RemoteOps.ToWebUrl(input));
    }

    [Theory]
    [InlineData(
        "https://github.com/team/repo",
        "feature/x",
        "main",
        "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData(
        "https://code.example.com/team/repo",
        "feature/x",
        "main",
        "https://code.example.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData(
        "https://dev.azure.com/org/project/_git/repo",
        "feature/x",
        "main",
        "https://dev.azure.com/org/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData(
        "https://org.visualstudio.com/project/_git/repo",
        "feature/x",
        "main",
        "https://org.visualstudio.com/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData(
        "https://gitlab.com/group/repo",
        "feature/x",
        "main",
        "https://gitlab.com/group/repo/-/merge_requests/new?merge_request[source_branch]=feature%2Fx&merge_request[target_branch]=main")]
    [InlineData(
        "https://gitlab.example.com/group/repo",
        "feature/x",
        "main",
        "https://gitlab.example.com/group/repo/-/merge_requests/new?merge_request[source_branch]=feature%2Fx&merge_request[target_branch]=main")]
    [InlineData("not a url", "feature/x", "main", "not a url")]
    public void ToPullRequestUrl_UsesHostSpecificCompareUrls(
        string webUrl,
        string sourceBranch,
        string baseBranch,
        string expected)
    {
        Assert.Equal(expected, RemoteOps.ToPullRequestUrl(webUrl, sourceBranch, baseBranch));
    }

    [Fact]
    public void ToPullRequestUrl_EscapesBranchNames()
    {
        var url = RemoteOps.ToPullRequestUrl(
            "https://github.com/team/repo",
            "release/1.0 rc",
            "release/0.9");

        Assert.Equal(
            "https://github.com/team/repo/compare/release%2F0.9...release%2F1.0%20rc?expand=1",
            url);
    }

    [Fact]
    public async Task FastForwardAsync_UpdatesNonCurrentBranchWithoutCheckout()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature");
            repo.Checkout("feature");
            repo.WriteFile("feature.txt", "remote");
            repo.Commit("Remote feature change");
            repo.Run("push", "--quiet", "origin", "feature");
            var remoteSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            repo.Run("reset", "--hard", "HEAD~1");
            repo.Checkout("main");

            await new RemoteOps(repo.Runner).FastForwardAsync(repo.RepoPath, "origin", "feature", "feature");

            Assert.Equal(remoteSha, repo.Run("rev-parse", "feature").StandardOutput.Trim());
            Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task FastForwardAsync_WhenNotFastForward_ThrowsGitException()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature");
            repo.Checkout("feature");
            repo.WriteFile("feature.txt", "remote");
            repo.Commit("Remote feature change");
            repo.Run("push", "--quiet", "origin", "feature");
            repo.Run("reset", "--hard", "HEAD~1");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local feature change");
            repo.Checkout("main");

            await Assert.ThrowsAsync<GitException>(() =>
                new RemoteOps(repo.Runner).FastForwardAsync(repo.RepoPath, "origin", "feature", "feature"));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_ReadsOriginOrFirstRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.com/team/repo.git");
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath);

        Assert.Equal("https://example.com/team/repo.git", url);
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_NoRemotes_ReturnsNull()
    {
        using var repo = new TempRepo();
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath);

        Assert.Null(url);
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_AddsFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-pullbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"]);
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            var log = new MemoryGitLog();
            var runner = new GitRunner(repo.Runner.ExecutablePath, log);

            await new RemoteOps(runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true));

            var entry = log.Entries.Last(logEntry => logEntry.Arguments.Contains("pull"));
            Assert.Contains("--ff-only", entry.Arguments);
            Assert.DoesNotContain("--rebase", entry.Arguments);
            Assert.DoesNotContain("--no-commit", entry.Arguments);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    private static string CreateBareRemote(TempRepo repo)
    {
        var path = Directory.CreateTempSubdirectory("woodpile-remote-").FullName;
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
