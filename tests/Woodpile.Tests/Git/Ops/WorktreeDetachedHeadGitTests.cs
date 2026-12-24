using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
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
        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path));

        var backup = await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false);

        Assert.False(Directory.Exists(_path));
        Assert.Equal((BackupKind.Branch, head, "detached-review-1-2"), (backup!.Kind, backup.Sha, backup.Branch));
        Assert.Equal(backup.RefName, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath)).RefName);
        await _backups.RestoreRefBackupAsync(_repo.RepoPath, backup.RefName);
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
                await _backups.CreateRefBackupAsync(_repo.RepoPath, BackupKind.Branch, head, "kept");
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

        var before = (await _backups.ListBackupsAsync(_repo.RepoPath)).Count;

        Assert.Null(await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path));
        Assert.Null(await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false));
        Assert.Equal(before, (await _backups.ListBackupsAsync(_repo.RepoPath)).Count);
    }

    [Fact]
    public async Task RefOfABisect_DoesNotCount()
    {
        var head = CommitInWorktree();
        _repo.Run("update-ref", "refs/bisect/bad", head);

        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path));
    }

    [Fact]
    public async Task WorktreeThatGitRefusesToDelete_KeepsNoBackup()
    {
        CommitInWorktree();
        File.WriteAllText(Path.Combine(_path, "new.txt"), "mine");

        await Assert.ThrowsAsync<GitException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false));

        Assert.True(File.Exists(Path.Combine(_path, "new.txt")));
        Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath));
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
        Assert.Equal(head, await _worktrees.ReadLostHeadAsync(_repo.RepoPath, _path));

        if (locked)
        {
            await Assert.ThrowsAsync<GitException>(() => _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false));
            Assert.Empty(await _backups.ListBackupsAsync(_repo.RepoPath));
            return;
        }

        Assert.Equal(head, (await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false))!.Sha);
        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath));
        Assert.Equal(head, Assert.Single(await _backups.ListBackupsAsync(_repo.RepoPath)).Sha);
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_NeedsNoBackupForABranch()
    {
        CommitInWorktree();
        _repo.Run("-C", _path, "switch", "--quiet", "-c", "kept");
        TestDirectory.Delete(_path);

        Assert.Null(await _worktrees.RemoveAsync(_repo.RepoPath, _path, force: false));
        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath));
    }

    private string CommitInWorktree()
    {
        _repo.Run("-C", _path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return Sha("HEAD", _path);
    }

    private string Sha(string revision, string? path = null) =>
        _repo.Run("-C", path ?? _repo.RepoPath, "rev-parse", revision).StandardOutput.Trim();
}
