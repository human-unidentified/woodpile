using System.Globalization;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class CommitOpsTests
{
    [Fact]
    public async Task CommitAndAmend_WorkWithStandardInputMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        var commits = new CommitOps(repo.Runner);

        await commits.CommitAsync(repo.RepoPath, "Initial subject\n\nBody line", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Initial subject\n\nBody line", await repo.ReadHeadMessageAsync());
        Assert.False(await commits.IsHeadOnRemoteAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        repo.WriteFile("file.txt", "changed");
        repo.Run("add", "file.txt");
        await commits.CommitAsync(repo.RepoPath, "Amended subject", amend: true, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Amended subject", await repo.ReadHeadMessageAsync());
        Assert.Equal(1, int.Parse(repo.Run("rev-list", "--count", "HEAD").StandardOutput.Trim(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Commit_SignOff_AddsSignedOffByLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        var commits = new CommitOps(repo.Runner);

        await commits.CommitAsync(repo.RepoPath, "Subject", signOff: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(
            "Signed-off-by: Woodpile Test <woodpile@example.invalid>",
            await repo.ReadHeadMessageAsync());
    }

    [Fact]
    public async Task Commit_NoVerify_SkipsFailingPreCommitHook()
    {
        using var repo = new TempRepo();
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "pre-commit");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            // Git skips a hook without the execute bit.
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        var commits = new CommitOps(repo.Runner);

        await Assert.ThrowsAsync<Woodpile.Git.Running.GitException>(
            () => commits.CommitAsync(repo.RepoPath, "Blocked", cancellationToken: TestContext.Current.CancellationToken));
        await commits.CommitAsync(repo.RepoPath, "Allowed", noVerify: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Allowed", await repo.ReadHeadMessageAsync());
    }

    [Fact]
    public async Task CommitAsync_CancelWhileHookRuns_FinishesCommit()
    {
        using var repo = new TempRepo();
        var started = Path.Combine(repo.RepoPath, ".git", "hook-started");
        var release = Path.Combine(repo.RepoPath, ".git", "hook-release");
        InstallPreCommitHook(repo,
            "#!/bin/sh\n: > .git/hook-started\ni=0\nwhile [ ! -f .git/hook-release ] && [ $i -lt 600 ]; do sleep 0.1; i=$((i+1)); done\n");
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        using var cancellation = new CancellationTokenSource();

        var commit = new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Slow commit", cancellationToken: cancellation.Token);
        while (!File.Exists(started))
        {
            Assert.False(commit.IsCompleted, "The commit ended before the hook started.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        await cancellation.CancelAsync();
        File.WriteAllText(release, string.Empty);
        await commit;

        Assert.Equal("Slow commit", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, ".git", "index.lock")));
    }

    [Fact]
    public async Task CommitAsync_CancelledBeforeStart_DoesNotCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "changed");
        repo.Run("add", "file.txt");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Never", cancellationToken: cancellation.Token));

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
    }

    private static void InstallPreCommitHook(TempRepo repo, string body)
    {
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "pre-commit");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, body);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task ReadIdentity_ReturnsConfiguredNameAndEmail()
    {
        using var repo = new TempRepo();

        var identity = await new CommitOps(repo.Runner).ReadIdentityAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal(new CommitIdentity("Woodpile Test", "woodpile@example.invalid"), identity);
        Assert.True(identity.IsComplete);
    }
}
