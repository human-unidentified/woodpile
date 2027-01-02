using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class WorktreePruneGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly WorktreeOps _worktrees;
    private readonly string _path;

    public WorktreePruneGitTests()
    {
        _worktrees = new WorktreeOps(_repo.Runner);
        _repo.WriteFile("file.txt", "one\n");
        _repo.Commit("Base");
        // Inside ".git", so the folder goes away with the repository.
        _path = Path.Combine(_repo.RepoPath, ".git", "review");
        _repo.Run("worktree", "add", "--quiet", "--detach", _path);
    }

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitOfAMissingWorktree_IsKeptAsABackup(bool onlyTheGitFileIsGone)
    {
        var head = CommitInWorktree();
        if (onlyTheGitFileIsGone)
        {
            File.Delete(Path.Combine(_path, ".git"));
        }
        else
        {
            TestDirectory.Delete(_path);
        }

        await _worktrees.PruneAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        var backup = Assert.Single(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal((BackupKind.Branch, head, "detached-review"), (backup.Kind, backup.Sha, backup.Branch));
    }

    [Theory]
    [InlineData("existing folder")]
    [InlineData("locked")]
    [InlineData("branch")]
    [InlineData("no commit")]
    [InlineData("broken HEAD")]
    public async Task WorktreeThatLosesNothing_NeedsNoBackup(string reason)
    {
        if (reason != "no commit")
        {
            CommitInWorktree();
        }

        switch (reason)
        {
            case "locked":
                _repo.Run("worktree", "lock", _path);
                break;
            case "branch":
                _repo.Run("-C", _path, "switch", "--quiet", "-c", "kept");
                break;
            case "broken HEAD":
                File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "worktrees", "review", "HEAD"), "");
                break;
        }

        if (reason != "existing folder")
        {
            TestDirectory.Delete(_path);
        }

        await _worktrees.PruneAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(reason is "existing folder" or "locked" ? 2 : 1, (await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Count);
        Assert.Empty(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HeadThatIsMissing_DoesNotStopThePrune()
    {
        var head = CommitInWorktree();
        var broken = Path.Combine(_repo.RepoPath, ".git", "broken");
        _repo.Run("worktree", "add", "--quiet", "--detach", broken);
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "worktrees", "broken", "HEAD"), new string('1', 40) + "\n");
        TestDirectory.Delete(_path);
        TestDirectory.Delete(broken);

        Assert.Equal(head, Assert.Single(await _worktrees.PruneAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Sha);

        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PruneThatCannotStartGit_KeepsNoBackup()
    {
        CommitInWorktree();
        TestDirectory.Delete(_path);

        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => _worktrees.PruneAsync(
            _repo.RepoPath, _ => throw new System.ComponentModel.Win32Exception(5), TestContext.Current.CancellationToken));

        Assert.Empty(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Single(await _worktrees.ReadLostPruneHeadsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FailureAfterTheFirstBackup_KeepsNoBackup()
    {
        CommitInWorktree();
        var second = Path.Combine(_repo.RepoPath, ".git", "second");
        _repo.Run("worktree", "add", "--quiet", "--detach", second);
        _repo.Run("-C", second, "commit", "--quiet", "--allow-empty", "-m", "Also only here");
        TestDirectory.Delete(_path);
        TestDirectory.Delete(second);
        var hook = Path.Combine(_repo.RepoPath, ".git", "hooks", "reference-transaction");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\n! grep -q detached-second\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await Assert.ThrowsAsync<GitException>(() => _worktrees.PruneAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(2, (await _worktrees.ReadLostPruneHeadsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task CancelAfterTheBackup_FinishesThePrune()
    {
        CommitInWorktree();
        TestDirectory.Delete(_path);
        using var cancellation = new CancellationTokenSource();
        var worktrees = new WorktreeOps(new GitRunner(_repo.Runner.ExecutablePath, new CancelOnUpdateRef(cancellation)));

        Assert.Single(await worktrees.PruneAsync(_repo.RepoPath, cancellationToken: cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    private string CommitInWorktree()
    {
        _repo.Run("-C", _path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return _repo.Run("-C", _path, "rev-parse", "HEAD").StandardOutput.Trim();
    }

    private sealed class CancelOnUpdateRef(CancellationTokenSource cancellation) : ICommandLog
    {
        public void Log(CommandLogEntry entry)
        {
            if (entry.Arguments.Contains("update-ref"))
            {
                cancellation.Cancel();
            }
        }
    }
}
