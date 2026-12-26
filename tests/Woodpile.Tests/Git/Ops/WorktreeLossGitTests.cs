using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class WorktreeLossGitTests : IDisposable
{
    private readonly TempRepo _child = SubmoduleTestHelpers.CreateChild();
    private readonly TempRepo _repo;
    private readonly WorktreeLossReader _reader;
    private readonly string _path;
    private readonly string _submodule;

    public WorktreeLossGitTests()
    {
        _repo = SubmoduleTestHelpers.CreateParentWithSubmodule(_child);
        _reader = new WorktreeLossReader(_repo.Runner);
        // Inside ".git", so the folder goes away with the repository.
        _path = Path.Combine(_repo.RepoPath, ".git", "linked");
        _submodule = Path.Combine(_path, "libs", "child");
        _repo.Run("worktree", "add", "--quiet", "-b", "linked", _path);
    }

    public void Dispose()
    {
        _repo.Dispose();
        _child.Dispose();
    }

    [Fact]
    public async Task SubmoduleThatIsNotInitialized_HasNothingToLose()
    {
        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));

        await new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false);
        Assert.False(Directory.Exists(_path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmoduleInitThatFails_NeedsForceAlthoughNothingIsLost(bool realInit)
    {
        Assert.False(await _reader.HasSubmoduleFoldersAsync(_path));
        if (realInit)
        {
            _repo.Run("config", "submodule.libs/child.url", Path.Combine(_repo.RepoPath, "missing"));
            Assert.Throws<GitException>(InitializeSubmodule);
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked", "modules"));
        }

        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.True(await _reader.HasSubmoduleFoldersAsync(_path));

        var worktrees = new WorktreeOps(_repo.Runner);
        await Assert.ThrowsAsync<GitException>(() => worktrees.RemoveAsync(_repo.RepoPath, _path, force: false));
        await worktrees.RemoveAsync(_repo.RepoPath, _path, force: true);
        Assert.False(Directory.Exists(_path));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task FolderThatIsAlreadyGone_StillShowsWhatOnlyItsSubmoduleHas(string relativePaths)
    {
        _repo.Run("config", "worktree.useRelativePaths", relativePaths);
        _repo.Run("worktree", "repair", _path);
        InitializeSubmodule();
        CommitInSubmodule("Only here");
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "stashed");
        RunInSubmodule("stash", "--quiet");
        TestDirectory.Delete(_path);

        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        Assert.Equal([new WorktreeSubmodule("libs/child", 1, 1)], shown);
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, [], (0, 0)));

        // git does not refuse here, so only the question protects the submodule.
        var gitDir = Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked");
        Assert.True(Directory.Exists(gitDir));
        await new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false);
        Assert.False(Directory.Exists(gitDir));
    }

    [Theory]
    [InlineData("new.txt")]
    [InlineData("libs/child/new.txt")]
    public async Task NewFileThatTheConfigHides_IsCounted(string file)
    {
        InitializeSubmodule();
        _repo.Run("config", "status.showUntrackedFiles", "no");
        RunInSubmodule("config", "status.showUntrackedFiles", "no");
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        Assert.Equal(0, await _reader.CountChangesAsync(_path));

        File.WriteAllText(Path.Combine(_path, file), "new");

        Assert.Equal(1, await _reader.CountChangesAsync(_path));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0)));
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_HasNothingElseToRead()
    {
        TestDirectory.Delete(_path);

        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.False(await _reader.HasSubmoduleFoldersAsync(_path));
        Assert.Null(await _reader.ReadIgnoredExampleAsync(_path));
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, [], (0, 0));
    }

    [Theory]
    [InlineData("dirty")]
    [InlineData("all")]
    public async Task ChangesInASubmoduleThatTheConfigIgnores_AreCounted(string ignore)
    {
        InitializeSubmodule();
        _repo.Run("config", "submodule.libs/child.ignore", ignore);
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        Assert.Equal(0, await _reader.CountChangesAsync(_path));

        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "edited");
        File.WriteAllText(Path.Combine(_submodule, "new.txt"), "new");

        Assert.Equal(1, await _reader.CountChangesAsync(_path));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0)));
    }

    [Fact]
    public async Task ChangedSubmoduleThatIsListed_IsNotAChangedFile()
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        CommitInSubmodule("Moved");
        Assert.Equal((1, 0), await _reader.ReadChangesAsync(_path, shown));
        Assert.Equal((1, 1), await _reader.ReadChangesAsync(_path, []));

        _repo.Run("-C", _path, "add", "libs/child");
        _repo.Run("-C", _path, "mv", ".gitmodules", "moved file.txt");
        File.WriteAllText(Path.Combine(_path, "new.txt"), "new");

        Assert.Equal((3, 2), await _reader.ReadChangesAsync(_path, shown));
    }

    [Fact]
    public async Task DirtySubmoduleThatTheQuestionListed_DoesNotConfirmANewFile()
    {
        InitializeSubmodule();
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "edited");
        var submodules = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        var shown = await _reader.ReadChangesAsync(_path, submodules);
        Assert.Equal((1, 0), shown);
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, submodules, shown);

        File.WriteAllText(Path.Combine(_path, "new.txt"), "late");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, submodules, shown));
    }

    [Fact]
    public async Task FileInThePlaceOfASubmodule_IsAChangedFile()
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        TestDirectory.Delete(_submodule);
        File.WriteAllText(_submodule, "a file now");

        Assert.Equal((1, 1), await _reader.ReadChangesAsync(_path, shown));
    }

    [Fact]
    public async Task CommitThatCameOnlyWithATag_IsOnNoRemoteBranch()
    {
        InitializeSubmodule();
        _child.Run("switch", "--quiet", "--detach");
        _child.Run("commit", "--quiet", "--allow-empty", "-m", "Tagged");
        _child.Run("tag", "v1");
        RunInSubmodule("fetch", "--quiet", "--tags");

        Assert.Equal(1, Assert.Single(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path)).CommitsOnNoRemoteBranch);
    }

    [Fact]
    public async Task CleanWorktree_ShowsWhatOnlyItsSubmoduleHas()
    {
        InitializeSubmodule();
        Assert.Equal([new WorktreeSubmodule("libs/child", 0, 0)], await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));

        RunInSubmodule("switch", "--quiet", "-c", "local");
        CommitInSubmodule("On a branch");
        RunInSubmodule("switch", "--quiet", "--detach", "origin/HEAD");
        CommitInSubmodule("On the detached HEAD");
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "stashed");
        RunInSubmodule("stash", "--quiet");
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "stashed again");
        RunInSubmodule("stash", "--quiet");
        _repo.Run("-C", _path, "commit", "--quiet", "-am", "Move the submodule");

        Assert.Equal(0, await _reader.CountChangesAsync(_path));
        Assert.Equal([new WorktreeSubmodule("libs/child", 2, 2)], await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        // git refuses here, and only "--force" deletes the submodule.
        await Assert.ThrowsAsync<GitException>(() => new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false));
    }

    [Fact]
    public async Task SubmoduleThatTheBranchNoLongerHas_IsStillShown()
    {
        InitializeSubmodule();
        _repo.Run("-C", _path, "rm", "--quiet", "libs/child");
        _repo.Run("-C", _path, "commit", "--quiet", "-m", "Remove the submodule");

        Assert.Equal("libs/child", Assert.Single(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path)).Path);
    }

    [Fact]
    public async Task RepositoryAddedAsASubmoduleWithItsOwnGitFolder_IsShown()
    {
        _repo.Run("clone", "--quiet", _child.RepoPath, Path.Combine(_path, "own"));
        _repo.Run("-C", _path, "add", "own");

        Assert.Equal([new WorktreeSubmodule("own", 0, 0)], await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmoduleOfAMissingWorktree_IsListedWhenItHasOwnCommits(bool onlyTheGitFileIsGone)
    {
        InitializeSubmodule();
        if (onlyTheGitFileIsGone)
        {
            CommitInSubmodule("Only here");
            Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath));
            File.Delete(Path.Combine(_path, ".git"));
            Assert.Equal(
                [new WorktreeSubmodule(Path.GetFullPath(_submodule), 1, 0)],
                await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath));
            return;
        }

        TestDirectory.Delete(_path);
        Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishedCommitInASubmoduleOfAMissingWorktree_IsNoLoss(bool shallow)
    {
        using var holder = new TempRepo();
        var clone = SubmoduleTestHelpers.ClonePublished(_child, _repo, holder, shallow);
        var worktree = Path.Combine(holder.RepoPath, "linked");
        holder.Run("-C", clone, "worktree", "add", "--quiet", "-b", "linked", worktree);
        holder.Run("-C", worktree, "submodule", "--quiet", "update", "--init");
        TestDirectory.Delete(worktree);

        Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(clone));
    }

    [Fact]
    public async Task IgnoredFiles_GiveAFileBeforeAFolder()
    {
        Assert.Null(await _reader.ReadIgnoredExampleAsync(_path));

        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), "build/\n.env\n");
        Directory.CreateDirectory(Path.Combine(_path, "build"));
        File.WriteAllText(Path.Combine(_path, "build", "out.txt"), "out");
        Assert.Equal("build/", await _reader.ReadIgnoredExampleAsync(_path));

        File.WriteAllText(Path.Combine(_path, "libs", ".env"), "secret");
        File.WriteAllText(Path.Combine(_path, "libs", "new.txt"), "new");
        Assert.Equal("libs/.env", await _reader.ReadIgnoredExampleAsync(_path));
    }

    [Theory]
    [InlineData("commit", true, true)]
    [InlineData("file", true, false)]
    [InlineData("file", false, true)]
    [InlineData("nothing", true, false)]
    [InlineData("nothing", false, false)]
    public async Task ChangeDuringTheQuestion_IsRefused(string change, bool changesConfirmed, bool refused)
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path);
        if (change == "commit")
        {
            CommitInSubmodule("Late");
        }
        else if (change == "file")
        {
            File.WriteAllText(Path.Combine(_path, "new.txt"), "late");
        }

        var error = await Record.ExceptionAsync(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, changesConfirmed ? (1, 1) : (0, 0)));

        Assert.Equal(refused, error is InvalidOperationException);
        Assert.True(error is null || error.Message.StartsWith("Nothing was deleted. ", StringComparison.Ordinal), error?.Message);
    }

    private void InitializeSubmodule() => _repo.Run("-C", _path, "submodule", "--quiet", "update", "--init");

    private void CommitInSubmodule(string message) =>
        RunInSubmodule("commit", "--quiet", "--allow-empty", "-m", message);

    private void RunInSubmodule(params string[] arguments) =>
        _repo.Run(["-C", _submodule, "-c", "user.name=Test", "-c", "user.email=test@example.com", .. arguments]);
}
