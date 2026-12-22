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

        await commits.CommitAsync(repo.RepoPath, "Initial subject\n\nBody line");
        Assert.Equal("Initial subject\n\nBody line", await commits.ReadLastCommitMessageAsync(repo.RepoPath));
        Assert.False(await commits.IsHeadOnRemoteAsync(repo.RepoPath));

        repo.WriteFile("file.txt", "changed");
        repo.Run("add", "file.txt");
        await commits.CommitAsync(repo.RepoPath, "Amended subject", amend: true);
        Assert.Equal("Amended subject", await commits.ReadLastCommitMessageAsync(repo.RepoPath));
        Assert.Equal(1, int.Parse(repo.Run("rev-list", "--count", "HEAD").StandardOutput.Trim()));
    }

    [Fact]
    public async Task Commit_SignOff_AddsSignedOffByLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        var commits = new CommitOps(repo.Runner);

        await commits.CommitAsync(repo.RepoPath, "Subject", signOff: true);

        Assert.Contains(
            "Signed-off-by: Woodpile Test <woodpile@example.invalid>",
            await commits.ReadLastCommitMessageAsync(repo.RepoPath));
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
            () => commits.CommitAsync(repo.RepoPath, "Blocked"));
        await commits.CommitAsync(repo.RepoPath, "Allowed", noVerify: true);

        Assert.Equal("Allowed", await commits.ReadLastCommitMessageAsync(repo.RepoPath));
    }

    [Fact]
    public async Task CommitAsync_CancelWhileHookRuns_FinishesCommit()
    {
        using var repo = new TempRepo();
        InstallPreCommitHook(repo, "#!/bin/sh\nsleep 2\n");
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Slow commit", cancellationToken: cancellation.Token);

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

        var identity = await new CommitOps(repo.Runner).ReadIdentityAsync(repo.RepoPath);

        Assert.Equal(new CommitIdentity("Woodpile Test", "woodpile@example.invalid"), identity);
        Assert.True(identity.IsComplete);
    }
}
