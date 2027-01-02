using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class LostFoundOpsGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly LostFoundOps _ops;

    public LostFoundOpsGitTests() => _ops = new LostFoundOps(_repo.Runner);

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Read_ARepositoryWithoutCommits_IsEmpty()
    {
        var list = await ReadAsync();

        Assert.Empty(list.Commits);
        Assert.Empty(list.Stashes);
    }

    [Fact]
    public async Task Read_FindsCommitsAfterResetAmendAndBranchDelete()
    {
        Commit("Base");
        Commit("Lost by reset 1");
        var reset = Commit("Lost by reset 2");
        _repo.Run("reset", "--hard", "HEAD~2");
        var amended = Commit("Потерян после amend");
        _repo.Run("commit", "--amend", "-m", "Amended");
        _repo.Run("switch", "-c", "feature/a");
        var deleted = Commit("Lost with the branch");
        _repo.Run("switch", "-");
        _repo.Run("branch", "-D", "feature/a");

        var list = await ReadAsync();

        Assert.Equal(new[] { reset, amended, deleted }.Order(), list.Commits.Select(commit => commit.Sha).Order());
        var commit = list.Commits.Single(candidate => candidate.Sha == amended);
        Assert.Equal("Потерян после amend", commit.Subject);
        Assert.EndsWith(": commit: Потерян после amend", commit.Source);
        Assert.False(list.IsIncomplete);
    }

    [Fact]
    public async Task Read_ACommitThatOnlyASnapshotKeeps_IsLost()
    {
        Commit("Base");
        var lost = Commit("Lost");
        _repo.WriteFile("a.txt", "unsaved");
        await new SnapshotOps(_repo.Runner).CreateAsync(_repo.RepoPath, Path.Combine(_repo.RepoPath, ".git"), SnapshotKind.Auto, 1024, cancellationToken: TestContext.Current.CancellationToken);
        _repo.Run("reset", "--hard", "HEAD~1");

        Assert.Equal(lost, Assert.Single((await ReadAsync()).Commits).Sha);
    }

    [Fact]
    public async Task Read_KeepsOutLiveStashesBackupsAndDetachedWorktrees()
    {
        Commit("Base");
        Stash("one");
        Stash("two");
        Stash("three");
        var backup = Commit("In a backup");
        _repo.Run("update-ref", "refs/woodpile/backup/20270102-030405", backup);
        _repo.Run("reset", "--hard", "HEAD~1");
        var worktree = Path.Combine(_repo.RepoPath, "linked");
        _repo.Run("worktree", "add", "--detach", worktree);
        _repo.Run("-C", worktree, "commit", "--allow-empty", "-m", "Detached");

        var list = await ReadAsync();

        Assert.Empty(list.Commits);
        Assert.Empty(list.Stashes);
    }

    [Fact]
    public async Task Read_ADroppedStashOnALostCommit_ListsBoth()
    {
        Commit("Base");
        var lost = Commit("Lost");
        Stash("my work");
        var stash = Output("rev-parse", "stash@{0}");
        _repo.Run("stash", "drop");
        _repo.Run("reset", "--hard", "HEAD~1");

        var list = await ReadAsync();

        Assert.Equal(lost, Assert.Single(list.Commits).Sha);
        Assert.Equal(stash, Assert.Single(list.Stashes).Sha);
    }

    [Fact]
    public async Task Read_ChangesNothing()
    {
        Commit("Base");
        Commit("Lost");
        _repo.Run("reset", "--hard", "HEAD~1");
        Stash("dropped");
        _repo.Run("stash", "drop");
        _repo.WriteFile("a.txt", "edit");
        var before = ReadGitFolder();

        await ReadAsync();

        Assert.Equal(before, ReadGitFolder());
    }

    [Fact]
    public async Task RestoreStash_AddsTheEntryOnce_AndKeepsTheFiles()
    {
        Commit("Base");
        Stash("my work");
        var sha = Output("rev-parse", "stash@{0}");
        _repo.Run("stash", "drop");
        var stash = Assert.Single((await ReadAsync()).Stashes);
        Assert.Equal(sha, stash.Sha);
        var status = Output("status", "--porcelain");

        await _ops.RestoreStashAsync(_repo.RepoPath, stash, TestContext.Current.CancellationToken);

        var entry = Assert.Single(await new StashOps(_repo.Runner).ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal((sha, stash.Subject), (entry.Sha, entry.Message));
        Assert.Equal(status, Output("status", "--porcelain"));
        Assert.Empty((await ReadAsync()).Stashes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _ops.RestoreStashAsync(_repo.RepoPath, stash, TestContext.Current.CancellationToken));
        Assert.Single(await new StashOps(_repo.Runner).ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreStash_ACommitThatIsNoStash_IsRefused()
    {
        var sha = Commit("Base");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _ops.RestoreStashAsync(
                _repo.RepoPath,
                new LostCommit(sha, DateTimeOffset.Now, "On main: x", 2, IsStash: true, Source: null),
                TestContext.Current.CancellationToken));

        Assert.Empty(Output("stash", "list"));
    }

    private Task<LostFoundList> ReadAsync() => _ops.ReadAsync(_repo.RepoPath, TestContext.Current.CancellationToken);

    private string Commit(string message)
    {
        _repo.WriteFile("a.txt", message);
        _repo.Commit(message);
        return Output("rev-parse", "HEAD");
    }

    private void Stash(string message)
    {
        _repo.WriteFile("a.txt", message);
        _repo.Run("stash", "push", "-m", message);
    }

    private string Output(params string[] arguments) => _repo.Run(arguments).StandardOutput.Trim();

    private List<string> ReadGitFolder() =>
        Directory.EnumerateFiles(_repo.RepoPath, "*", SearchOption.AllDirectories)
            .Select(path => $"{path} {new FileInfo(path).Length} {File.GetLastWriteTimeUtc(path):O}")
            .Order(StringComparer.Ordinal)
            .ToList();
}
