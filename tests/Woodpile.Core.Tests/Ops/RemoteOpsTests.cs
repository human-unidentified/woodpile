using Woodpile.Core.Tests.Fixtures;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Core.Tests.Ops;

public sealed class RemoteOpsTests
{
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
        "https://code.example.com/team/repo")]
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

    [Theory]
    [InlineData(true, "--rebase", "--no-rebase")]
    [InlineData(false, "--no-rebase", "--rebase")]
    public async Task PullWithOptionsAsync_PassesExplicitStrategyFlag(bool rebase, string expected, string unexpected)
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
            var log = new MemoryCommandLog();
            var runner = new GitRunner(repo.Runner.ExecutablePath, log);

            await new RemoteOps(runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", Rebase: rebase));

            var entry = log.Entries.Last(logEntry => logEntry.Arguments.Contains("pull"));
            Assert.Contains(expected, entry.Arguments);
            Assert.DoesNotContain(unexpected, entry.Arguments);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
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
            var log = new MemoryCommandLog();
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

    [Fact]
    public async Task DeleteBranchAsync_DeletesRemoteBranchOnNamedRemote()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "upstream", barePath);
            repo.Run("push", "--quiet", "upstream", "main");
            repo.Branch("feature");
            repo.Run("push", "--quiet", "upstream", "feature");
            var operations = new RemoteOps(repo.Runner);

            await operations.DeleteBranchAsync(repo.RepoPath, "upstream", "feature");

            var heads = (await repo.Runner.RunAsync(barePath, ["branch", "--list"])).StandardOutput;
            Assert.DoesNotContain("feature", heads);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PushWithOptionsAsync_UsesNamedRemote()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "upstream", barePath);

            await new RemoteOps(repo.Runner).PushWithOptionsAsync(
                repo.RepoPath,
                new PushOptions("upstream", "main", "main", Track: true));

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
    public async Task MergeAsync_MergesRemoteTrackingBranch()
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
            repo.WriteFile("feature.txt", "feature");
            repo.Commit("Feature commit");
            repo.Run("push", "--quiet", "origin", "feature");
            var featureSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            repo.Checkout("main");
            repo.Run("branch", "-D", "feature");
            repo.Run("fetch", "--quiet", "origin");

            var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "origin/feature");

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
            Assert.Equal(featureSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task ForcePush_WhenFetchedForeignCommitNotIntegrated_ThrowsGitException()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "-u", "origin", "main");

            other.Run("remote", "add", "origin", barePath);
            other.Run("fetch", "--quiet", "origin");
            other.Run("checkout", "--quiet", "-B", "main", "origin/main");
            other.WriteFile("foreign.txt", "foreign");
            other.Commit("Foreign commit");
            other.Run("push", "--quiet", "origin", "main");
            var foreignSha = other.Run("rev-parse", "HEAD").StandardOutput.Trim();

            // The background fetch learns the foreign tip, so the lease matches it.
            repo.Run("fetch", "--quiet", "origin");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");

            var operations = new RemoteOps(repo.Runner);
            Func<Task> push = () => operations.PushWithOptionsAsync(
                repo.RepoPath,
                new PushOptions("origin", "main", "main", ForcePush: true));

            await Assert.ThrowsAsync<GitException>(push);

            var pushed = await repo.Runner.RunAsync(
                barePath,
                ["rev-parse", "refs/heads/main"],
                new GitOptions { BackgroundRead = true });
            Assert.Equal(foreignSha, pushed.StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task ForcePush_WhenRemoteUnchanged_ForcePushes()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "-u", "origin", "main");
            repo.WriteFile("file.txt", "first");
            repo.Commit("First commit");
            repo.Run("push", "--quiet", "origin", "main");
            repo.Run("reset", "--quiet", "--hard", "HEAD~1");
            repo.WriteFile("file.txt", "rewritten");
            repo.Commit("Rewritten commit");
            var rewrittenSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            var operations = new RemoteOps(repo.Runner);
            await operations.PushWithOptionsAsync(
                repo.RepoPath,
                new PushOptions("origin", "main", "main", ForcePush: true));

            var pushed = await repo.Runner.RunAsync(
                barePath,
                ["rev-parse", "refs/heads/main"],
                new GitOptions { BackgroundRead = true });
            Assert.Equal(rewrittenSha, pushed.StandardOutput.Trim());
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_FastForwardsToRemoteCommit()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            var remoteSha = other.Run("rev-parse", "HEAD").StandardOutput.Trim();

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true));

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(remoteSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            Assert.Equal("remote", File.ReadAllText(Path.Combine(repo.RepoPath, "remote.txt")));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_RejectsDivergedBranch()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");
            var localSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await Assert.ThrowsAsync<GitException>(() => new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true)));

            Assert.Equal(localSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            Assert.False(File.Exists(Path.Combine(repo.RepoPath, "remote.txt")));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullWithOptionsAsync_Merge_WithConflict_ReturnsExitCodeOneAndMergingState()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local");
            repo.Commit("Local change");

            var result = await new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main"));

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(RepoState.Merging, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchWithOptionsAsync_Prune_RemovesRemoteTrackingRefOfDeletedBranch(bool prune)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, barePath);
            other.Branch("topic");
            other.Run("push", "--quiet", "origin", "topic");
            repo.Run("fetch", "--quiet", "origin");
            Assert.Equal(0, repo.Run("rev-parse", "--verify", "--quiet", "refs/remotes/origin/topic").ExitCode);
            other.Run("push", "--quiet", "origin", "--delete", "topic");

            await new RemoteOps(repo.Runner).FetchWithOptionsAsync(
                repo.RepoPath,
                new FetchOptions(Prune: prune, Tags: false, RemoteName: "origin", AllRemotes: false));

            var trackingRefs = repo.Run("for-each-ref", "--format=%(refname)", "refs/remotes/origin/topic").StandardOutput;
            Assert.Equal(!prune, trackingRefs.Contains("refs/remotes/origin/topic", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    // Both repositories start from the same "Base commit" on main and track origin/main.
    private static void SeedRemote(TempRepo repo, TempRepo other, string barePath)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base commit");
        repo.Run("remote", "add", "origin", barePath);
        repo.Run("push", "--quiet", "-u", "origin", "main");
        other.Run("remote", "add", "origin", barePath);
        other.Run("fetch", "--quiet", "origin");
        other.Run("checkout", "--quiet", "-B", "main", "origin/main");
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
