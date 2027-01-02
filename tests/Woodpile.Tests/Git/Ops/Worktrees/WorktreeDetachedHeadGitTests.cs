using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class WorktreeDetachedHeadGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly WorktreeOps _worktrees;
    private readonly RewriteOps _backups;
    private readonly string _path;

    public WorktreeDetachedHeadGitTests()
    {
        _worktrees = new WorktreeOps(_repo.Runner);
        _backups = new RewriteOps(_repo.Runner);
        _repo.WriteFile("file.txt", "one\n");
        _repo.Commit("Base");
        // Inside ".git", so the folder goes away with the repository.
        _path = Path.Combine(_repo.RepoPath, ".git", "review 1.2");
        _repo.Run("worktree", "add", "--quiet", "--detach", _path);
    }

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task CommitThatNoRefHas_IsKeptAsABranchBackup()
    {
        var head = CommitInWorktree();
        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));

        var backup = await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(_path));
        Assert.Equal((BackupKind.Branch, head, "detached-review-1-2"), (backup!.Kind, backup.Sha, backup.Branch));
        Assert.Equal(backup.RefName, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).RefName);
        await _backups.RestoreRefBackupAsync(_repo.RepoPath, backup.RefName, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(head, Sha("refs/heads/detached-review-1-2"));
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("tag")]
    [InlineData("backup")]
    [InlineData("later branch")]
    [InlineData("checked out branch")]
    [InlineData("no commit")]
    public async Task CommitThatARefHas_NeedsNoBackup(string holder)
    {
        var head = holder == "no commit" ? Sha("HEAD") : CommitInWorktree();
        switch (holder)
        {
            case "branch":
                _repo.Run("branch", "kept", head);
                break;
            case "tag":
                _repo.Run("tag", "-a", "-m", "Kept", "kept", head);
                break;
            case "backup":
                await _backups.CreateRefBackupAsync(_repo.RepoPath, BackupKind.Branch, head, "kept", TestContext.Current.CancellationToken);
                break;
            case "later branch":
                CommitInWorktree();
                _repo.Run("branch", "kept", Sha("HEAD", _path));
                _repo.Run("-C", _path, "switch", "--quiet", "--detach", head);
                break;
            case "checked out branch":
                _repo.Run("-C", _path, "switch", "--quiet", "-c", "kept");
                break;
        }

        var before = (await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Count;

        Assert.Null(await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));
        Assert.Null(await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(before, (await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task RefOfABisect_DoesNotCount()
    {
        var head = CommitInWorktree();
        _repo.Run("update-ref", "refs/bisect/bad", head);

        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastRefDeletedDuringFinalCheck_PreservesDetachedCommit(bool tag)
    {
        var head = CommitInWorktree();
        if (tag)
        {
            _repo.Run("tag", "kept", head);
        }
        else
        {
            _repo.Run("branch", "kept", head);
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: true, beforeRemove: _ =>
            {
                if (tag)
                {
                    _repo.Run("tag", "-d", "kept");
                }
                else
                {
                    _repo.Run("branch", "-D", "kept");
                }
                return Task.CompletedTask;
            }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Nothing was deleted", error.Message);
        Assert.True(Directory.Exists(_path));
        Assert.Equal(head, Sha("HEAD", _path));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WorktreeThatGitRefusesToDelete_KeepsNoBackup()
    {
        CommitInWorktree();
        File.WriteAllText(Path.Combine(_path, "new.txt"), "mine");

        await Assert.ThrowsAsync<GitException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(File.Exists(Path.Combine(_path, "new.txt")));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RemoveThatCannotStartGit_KeepsNoBackup()
    {
        var head = CommitInWorktree();

        // Only "worktree remove" reports its output, and the runner does it right before it starts the process.
        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => _worktrees.RemoveAsync(
            _repo.RepoPath, _path, force: false, onOutput: _ => throw new System.ComponentModel.Win32Exception(5), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(head, Sha("HEAD", _path));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FinalCheckRunsAfterBackupAndCanRefuseRemoval()
    {
        var head = CommitInWorktree();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: true, beforeRemove: async token =>
            {
                Assert.Equal(head, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath, token)).Sha);
                throw new InvalidOperationException("refused");
            }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(Directory.Exists(_path));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(head, Sha("HEAD", _path));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    [InlineData("cancel")]
    public async Task FinalCheckFailureOrCancellation_RemovesTheNewBackup(string failure)
    {
        var head = CommitInWorktree();
        using var source = new CancellationTokenSource();
        var error = await Record.ExceptionAsync(() => _worktrees.RemoveAsync(
            _repo.RepoPath, _path, force: true, beforeRemove: token =>
            {
                if (failure == "cancel")
                {
                    source.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                throw failure == "access" ? new UnauthorizedAccessException("check failed") : new IOException("check failed");
            }, cancellationToken: source.Token));

        Assert.True(failure switch
        {
            "cancel" => error is OperationCanceledException,
            "access" => error is UnauthorizedAccessException,
            _ => error is IOException,
        });
        Assert.True(Directory.Exists(_path));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(head, Sha("HEAD", _path));
    }

    [Fact]
    public async Task CancellationAfterFinalCheck_PreventsRemoval()
    {
        CommitInWorktree();
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _worktrees.RemoveAsync(
            _repo.RepoPath, _path, force: true, beforeRemove: _ =>
            {
                source.Cancel();
                return Task.CompletedTask;
            }, cancellationToken: source.Token));
        Assert.True(Directory.Exists(_path));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FailedFinalCheck_KeepsBackupWhenDetachedHeadMoved()
    {
        var head = CommitInWorktree();
        await Assert.ThrowsAsync<IOException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: true, beforeRemove: _ =>
            {
                _repo.Run("-C", _path, "switch", "--quiet", "--detach", "HEAD^");
                throw new IOException("check failed");
            }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(Directory.Exists(_path));
        Assert.Equal(head, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Sha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetachedHeadMovesDuringFinalCheck_RefusesRemoval(bool needsBackup)
    {
        if (needsBackup)
        {
            CommitInWorktree();
        }
        string? laterHead = null;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: true, beforeRemove: _ =>
            {
                laterHead = CommitInWorktree();
                return Task.CompletedTask;
            }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("detached HEAD changed", error.Message);
        Assert.True(Directory.Exists(_path));
        Assert.Equal(laterHead, Sha("HEAD", _path));
    }

    [Fact]
    public async Task DetachedHeadMovesAwayAndBack_BackupUsesCapturedCommit()
    {
        var original = CommitInWorktree();
        var changed = false;
        var log = new CallbackLog(entry =>
        {
            if (!changed && entry.Arguments.Contains("HEAD^{commit}"))
            {
                changed = true;
                _repo.Run("-C", _path, "switch", "--quiet", "--detach", "HEAD^");
            }
        });
        var operations = new WorktreeOps(new GitRunner(_repo.Runner.ExecutablePath, log));

        var backup = await operations.RemoveAsync(_repo.RepoPath, _path, force: true, beforeRemove: _ =>
        {
            _repo.Run("-C", _path, "switch", "--quiet", "--detach", original);
            return Task.CompletedTask;
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(changed);
        Assert.NotNull(backup);
        Assert.Equal(original, backup.Sha);
        Assert.Equal(original, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Sha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FolderThatIsAlreadyGone_StillGivesABackup(bool locked)
    {
        var head = CommitInWorktree();
        if (locked)
        {
            _repo.Run("worktree", "lock", _path);
        }

        TestDirectory.Delete(_path);
        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));

        if (locked)
        {
            await Assert.ThrowsAsync<GitException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
            return;
        }

        Assert.Equal(head, (await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken))!.Sha);
        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(head, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken)).Sha);
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_NeedsNoBackupForABranch()
    {
        CommitInWorktree();
        _repo.Run("-C", _path, "switch", "--quiet", "-c", "kept");
        TestDirectory.Delete(_path);

        Assert.Null(await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    private sealed class CallbackLog(Action<CommandLogEntry> callback) : ICommandLog
    {
        public void Log(CommandLogEntry entry) => callback(entry);
    }

    private string CommitInWorktree()
    {
        _repo.Run("-C", _path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return Sha("HEAD", _path);
    }

    private string Sha(string revision, string? path = null) =>
        _repo.Run("-C", path ?? _repo.RepoPath, "rev-parse", revision).StandardOutput.Trim();
}
