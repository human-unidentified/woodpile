using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemotePushTests
{
    [Fact]
    public async Task DeleteBranchAsync_DeletesRemoteBranchOnNamedRemote()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "upstream", barePath);
            repo.Run("push", "--quiet", "upstream", "main");
            repo.Branch("feature");
            repo.Run("push", "--quiet", "upstream", "feature");
            var operations = new RemoteOps(repo.Runner);

            await operations.DeleteBranchAsync(repo.RepoPath, "upstream", "feature", repo.Run("rev-parse", "feature").StandardOutput.Trim());

            var heads = (await repo.Runner.RunAsync(barePath, ["branch", "--list"])).StandardOutput;
            Assert.DoesNotContain("feature", heads);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteBranchAsync_Refused_SaysWhy(bool goneOnRemote)
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.WriteFile("file.txt", "base");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main:topic");
            var seen = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            if (goneOnRemote)
            {
                repo.Run("push", "--quiet", barePath, ":refs/heads/topic");
            }
            else
            {
                File.WriteAllText(Path.Combine(barePath, "hooks", "pre-receive"), "#!/bin/sh\nexit 1\n");
                MakeExecutable(Path.Combine(barePath, "hooks", "pre-receive"));
            }

            var exception = await Assert.ThrowsAsync<GitException>(
                () => new RemoteOps(repo.Runner).DeleteBranchAsync(repo.RepoPath, "origin", "topic", seen));

            Assert.Contains(
                goneOnRemote ? "changed or was already deleted there" : "[remote rejected] (pre-receive hook declined)",
                exception.StandardError);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task PushWithOptionsAsync_UsesNamedRemote()
    {
        using var repo = new TempRepo();
        var barePath = CreateBareRemote();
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
    public async Task ForcePush_WhenFetchedForeignCommitNotIntegrated_ThrowsGitException()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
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
        var barePath = CreateBareRemote();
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
}
