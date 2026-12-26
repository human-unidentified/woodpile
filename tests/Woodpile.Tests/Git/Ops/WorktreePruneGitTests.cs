using Woodpile.Git.Model;
using Woodpile.Git.Ops;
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

        await _worktrees.PruneAsync(_repo.RepoPath);

        Assert.Single(await _worktrees.ListAsync(_repo.RepoPath));
        var backup = Assert.Single(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath));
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

        await _worktrees.PruneAsync(_repo.RepoPath);

        Assert.Equal(reason is "existing folder" or "locked" ? 2 : 1, (await _worktrees.ListAsync(_repo.RepoPath)).Count);
        Assert.Empty(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath));
    }

    private string CommitInWorktree()
    {
        _repo.Run("-C", _path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return _repo.Run("-C", _path, "rev-parse", "HEAD").StandardOutput.Trim();
    }
}
