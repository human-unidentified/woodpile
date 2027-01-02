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
        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));

        await new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(Directory.Exists(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninitializedGitlink_WithFileIsUnsafeRegardlessOfMetadata(bool metadata)
    {
        if (metadata)
        {
            Directory.CreateDirectory(Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked", "modules"));
        }
        Directory.CreateDirectory(Path.Combine(_submodule, "nested"));
        Assert.Empty(await _reader.ReadUnsafeGitlinksAsync(_path, [], TestContext.Current.CancellationToken));
        File.WriteAllText(Path.Combine(_submodule, "nested", "ignored.txt"), "keep");
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), "*.txt\n");

        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, [], TestContext.Current.CancellationToken));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, [], (1, 1), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("libs/child", error.Message);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_submodule, "nested", "ignored.txt")));
    }

    [Fact]
    public async Task InitializedGitlink_IsSafeOnlyWhenDisclosed()
    {
        InitializeSubmodule();
        var submodules = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);

        Assert.Empty(await _reader.ReadUnsafeGitlinksAsync(_path, submodules, TestContext.Current.CancellationToken));
        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, [], TestContext.Current.CancellationToken));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task SymlinkInsideUninitializedGitlink_IsUnsafe()
    {
        Directory.CreateDirectory(_submodule);
        File.CreateSymbolicLink(Path.Combine(_submodule, "link"), "missing-target");

        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, []));
    }

    [Fact]
    public async Task RegularFileReplacingGitlink_IsAChangeRatherThanAnUnsafeDirectory()
    {
        Directory.Delete(_submodule);
        File.WriteAllText(_submodule, "replacement");
        Assert.Empty(await _reader.ReadUnsafeGitlinksAsync(_path, [], TestContext.Current.CancellationToken));
        Assert.True((await _reader.ReadChangesAsync(_path, [], TestContext.Current.CancellationToken)).Files > 0);
    }

    [Fact]
    public async Task AssumedUnchangedGitlinkReplacedByFile_IsCounted()
    {
        _repo.Run("-C", _path, "update-index", "--assume-unchanged", "libs/child");
        Directory.Delete(_submodule);
        File.WriteAllText(_submodule, "replacement");
        Assert.Empty(_repo.Run("-C", _path, "status", "--porcelain").StandardOutput);
        Assert.Equal((1, 1), await _reader.ReadChangesAsync(_path, [], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SuffixOfAnotherStatusPath_DoesNotHideAReplacement()
    {
        var sha = _child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.Run("-C", _path, "update-index", "--add", "--cacheinfo", $"160000,{sha},child");
        _repo.Run("-C", _path, "update-index", "--assume-unchanged", "child");
        File.WriteAllText(Path.Combine(_path, "child"), "keep");
        _repo.Run("-C", _path, "submodule", "--quiet", "add", _child.RepoPath, "other child");
        _repo.Run("-C", _path, "commit", "--quiet", "-am", "Add gitlinks");
        File.WriteAllText(Path.Combine(_path, "other child", "child.txt"), "changed");
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);

        Assert.Contains("other child", _repo.Run("-C", _path, "status", "--porcelain").StandardOutput);
        Assert.True((await _reader.ReadChangesAsync(_path, shown, TestContext.Current.CancellationToken)).Files > 0);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task GitDirectoryPointer_WithLineEnding_IsReadLikeGit(string lineEnding)
    {
        var gitFile = Path.Combine(_path, ".git");
        var pointer = File.ReadAllText(gitFile).TrimEnd('\r', '\n');
        var attributes = File.GetAttributes(gitFile);
        File.SetAttributes(gitFile, attributes & ~(FileAttributes.Hidden | FileAttributes.ReadOnly | FileAttributes.System));
        File.WriteAllText(gitFile, pointer + lineEnding);

        Assert.NotEmpty(_repo.Run("-C", _path, "rev-parse", "--git-dir").StandardOutput);
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        Assert.Empty(shown);
        Assert.Contains("libs/child", await _reader.ReadGitlinkSnapshotAsync(_path, shown, TestContext.Current.CancellationToken));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task GitlinkSymlink_IsNotTraversedByMetadataDiscovery()
    {
        Directory.Delete(_submodule);
        Directory.CreateSymbolicLink(_submodule, _child.RepoPath);

        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, []));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task MetadataSymlink_IsRefused()
    {
        var modules = Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked", "modules");
        Directory.CreateSymbolicLink(modules, Path.Combine(_child.RepoPath, ".git"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.Contains("cannot be verified", error.Message);
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task GitDirectoryPointerThroughSymlink_IsRefusedBeforeDiscovery()
    {
        InitializeSubmodule();
        var link = Path.Combine(_repo.RepoPath, ".git", "linked-target");
        Directory.CreateSymbolicLink(link, Path.Combine(_child.RepoPath, ".git"));
        MoveCheckoutGitEntry();
        File.WriteAllText(Path.Combine(_submodule, ".git"), $"gitdir: {link}\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.Contains("link", error.Message);
        Assert.Equal("one", File.ReadAllText(Path.Combine(_submodule, "child.txt")));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task GitDirectoryPointerThroughLinkThenParent_IsRefused()
    {
        InitializeSubmodule();
        MoveCheckoutGitEntry();
        var parent = Path.Combine(_repo.RepoPath, ".git");
        var link = Path.Combine(parent, "hop");
        Directory.CreateSymbolicLink(link, _child.RepoPath);
        File.WriteAllText(Path.Combine(_submodule, ".git"),
            $"gitdir: {Path.Combine(parent, "hop", "..", "saved-submodule")}\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ReadSubmodulesAsync(_repo.RepoPath, _path));
        Assert.Contains("link", error.Message);
        Assert.Equal("one", File.ReadAllText(Path.Combine(_submodule, "child.txt")));
    }

    [Fact]
    public async Task StaleMetadataDoesNotDiscloseAnotherGitDirectory()
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        MoveCheckoutGitEntry();
        File.WriteAllText(Path.Combine(_submodule, ".git"), $"gitdir: {Path.Combine(_child.RepoPath, ".git")}\n");

        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, shown, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("lib ")]
    [InlineData("lib\n")]
    [InlineData("lib\r")]
    public async Task InitializedSubmoduleWithTrailingCharacter_IsDisclosed(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        _repo.Run("-C", _path, "submodule", "--quiet", "add", "--name", "test-module", _child.RepoPath, name);
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);

        Assert.Contains(shown, submodule => submodule.Path == name);
        Assert.Empty(await _reader.ReadUnsafeGitlinksAsync(_path, shown, TestContext.Current.CancellationToken));
    }

    [NeedsFact(MachineAbility.DenyList)]
    public async Task UnreadableGitlink_IsUnsafe()
    {
        Directory.CreateDirectory(_submodule);
        FolderAccess.DenyList(_submodule);
        try
        {
            Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, []));
        }
        finally
        {
            FolderAccess.Reset(_submodule);
        }
    }

    [Fact]
    public async Task InitializedSibling_DoesNotHideFilesInUninitializedGitlink()
    {
        _repo.Run("-C", _path, "submodule", "--quiet", "add", _child.RepoPath, "sibling");
        Directory.CreateDirectory(_submodule);
        File.WriteAllText(Path.Combine(_submodule, "keep"), "original");
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);

        Assert.Contains(shown, submodule => submodule.Path == "sibling");
        Assert.Equal(["libs/child"], await _reader.ReadUnsafeGitlinksAsync(_path, shown, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedGitlink_HandlesUninitializedAndLegacyCheckouts(bool initialized)
    {
        InitializeSubmodule();
        _repo.Run("-C", _submodule, "submodule", "--quiet", "add", _child.RepoPath, "nested");
        var nested = Path.Combine(_submodule, "nested");
        if (initialized)
        {
            _repo.Run("-C", _submodule, "submodule", "deinit", "--force", "--", "nested");
            Directory.Delete(nested);
            _repo.Run("clone", "--quiet", _child.RepoPath, nested);
        }
        else
        {
            _repo.Run("-C", _submodule, "submodule", "deinit", "--force", "--", "nested");
            File.WriteAllText(Path.Combine(nested, "keep"), "original");
        }

        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        Assert.Contains(shown, submodule => submodule.Path == "libs/child");
        Assert.Equal(initialized, shown.Any(submodule => submodule.Path == "libs/child/nested"));
        var unsafePaths = await _reader.ReadUnsafeGitlinksAsync(_path, shown, TestContext.Current.CancellationToken);
        Assert.Equal(initialized ? [] : ["libs/child/nested"], unsafePaths);
    }

    [Fact]
    public async Task NestedGitlinkRemovedFromIndex_RemainsInSnapshot()
    {
        InitializeSubmodule();
        var sha = _child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.Run("-C", _submodule, "update-index", "--add", "--cacheinfo", $"160000,{sha},nested");
        var nested = Path.Combine(_submodule, "nested");
        Directory.CreateDirectory(nested);
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        var snapshot = await _reader.ReadGitlinkSnapshotAsync(_path, shown, TestContext.Current.CancellationToken);
        Assert.Contains("libs/child/nested", snapshot);
        _repo.Run("-C", _submodule, "rm", "--cached", "-f", "--", "nested");
        Directory.CreateDirectory(nested);
        var file = Path.Combine(nested, "keep");
        File.WriteAllText(file, "original");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (1, 1), snapshot, TestContext.Current.CancellationToken));

        Assert.Contains("libs/child/nested", error.Message);
        Assert.Equal("original", File.ReadAllText(file));
    }

    [Fact]
    public async Task NestedVerifiedCheckoutRemovedFromIndex_IsRefused()
    {
        InitializeSubmodule();
        _repo.Run("-C", _submodule, "submodule", "--quiet", "add", _child.RepoPath, "nested");
        var nested = Path.Combine(_submodule, "nested");
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        var snapshot = await _reader.ReadGitlinkSnapshotAsync(_path, shown, TestContext.Current.CancellationToken);
        Assert.Contains("libs/child/nested", snapshot);
        _repo.Run("-C", _submodule, "rm", "--cached", "-f", "--", "nested");
        var file = Path.Combine(nested, "keep.txt");
        File.WriteAllText(file, "original");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (1, 1), snapshot, TestContext.Current.CancellationToken));

        Assert.Contains("libs/child/nested", error.Message);
        Assert.Equal("original", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmoduleInitThatFails_NeedsForceAlthoughNothingIsLost(bool realInit)
    {
        Assert.False(await _reader.HasSubmoduleFoldersAsync(_path, TestContext.Current.CancellationToken));
        if (realInit)
        {
            _repo.Run("config", "submodule.libs/child.url", Path.Combine(_repo.RepoPath, "missing"));
            Assert.Throws<GitException>(InitializeSubmodule);
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked", "modules"));
        }

        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));
        Assert.True(await _reader.HasSubmoduleFoldersAsync(_path, TestContext.Current.CancellationToken));

        var worktrees = new WorktreeOps(_repo.Runner);
        await Assert.ThrowsAsync<GitException>(() => worktrees.RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));
        await worktrees.RemoveAsync(_repo.RepoPath, _path, force: true, cancellationToken: TestContext.Current.CancellationToken);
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

        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        Assert.Equal([new WorktreeSubmodule("libs/child", 1, 1)], WithoutGitDirectory(shown));
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0), cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, [], (0, 0), cancellationToken: TestContext.Current.CancellationToken));

        // git does not refuse here, so only the question protects the submodule.
        var gitDir = Path.Combine(_repo.RepoPath, ".git", "worktrees", "linked");
        Assert.True(Directory.Exists(gitDir));
        await new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken);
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
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        Assert.Equal(0, await _reader.CountChangesAsync(_path, TestContext.Current.CancellationToken));

        File.WriteAllText(Path.Combine(_path, file), "new");

        Assert.Equal(1, await _reader.CountChangesAsync(_path, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_HasNothingElseToRead()
    {
        TestDirectory.Delete(_path);

        Assert.Empty(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken));
        Assert.False(await _reader.HasSubmoduleFoldersAsync(_path, TestContext.Current.CancellationToken));
        Assert.Null(await _reader.ReadIgnoredExampleAsync(_path, TestContext.Current.CancellationToken));
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, [], (0, 0), cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("dirty")]
    [InlineData("all")]
    public async Task ChangesInASubmoduleThatTheConfigIgnores_AreCounted(string ignore)
    {
        InitializeSubmodule();
        _repo.Run("config", "submodule.libs/child.ignore", ignore);
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        Assert.Equal(0, await _reader.CountChangesAsync(_path, TestContext.Current.CancellationToken));

        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "edited");
        File.WriteAllText(Path.Combine(_submodule, "new.txt"), "new");

        Assert.Equal(1, await _reader.CountChangesAsync(_path, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, (0, 0), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ChangedSubmoduleThatIsListed_IsNotAChangedFile()
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        CommitInSubmodule("Moved");
        Assert.Equal((1, 0), await _reader.ReadChangesAsync(_path, shown, TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), await _reader.ReadChangesAsync(_path, [], TestContext.Current.CancellationToken));

        _repo.Run("-C", _path, "add", "libs/child");
        _repo.Run("-C", _path, "mv", ".gitmodules", "moved file.txt");
        File.WriteAllText(Path.Combine(_path, "new.txt"), "new");

        Assert.Equal((3, 2), await _reader.ReadChangesAsync(_path, shown, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DirtySubmoduleThatTheQuestionListed_DoesNotConfirmANewFile()
    {
        InitializeSubmodule();
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "edited");
        var submodules = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        var shown = await _reader.ReadChangesAsync(_path, submodules, TestContext.Current.CancellationToken);
        Assert.Equal((1, 0), shown);
        await _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, submodules, shown, cancellationToken: TestContext.Current.CancellationToken);

        File.WriteAllText(Path.Combine(_path, "new.txt"), "late");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, submodules, shown, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FileInThePlaceOfASubmodule_IsAChangedFile()
    {
        InitializeSubmodule();
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        TestDirectory.Delete(_submodule);
        File.WriteAllText(_submodule, "a file now");

        Assert.Equal((1, 1), await _reader.ReadChangesAsync(_path, shown, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CommitThatCameOnlyWithATag_IsOnNoRemoteBranch()
    {
        InitializeSubmodule();
        _child.Run("switch", "--quiet", "--detach");
        _child.Run("commit", "--quiet", "--allow-empty", "-m", "Tagged");
        _child.Run("tag", "v1");
        RunInSubmodule("fetch", "--quiet", "--tags");

        Assert.Equal(1, Assert.Single(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken)).CommitsOnNoRemoteBranch);
    }

    [Fact]
    public async Task CleanWorktree_ShowsWhatOnlyItsSubmoduleHas()
    {
        InitializeSubmodule();
        Assert.Equal([new WorktreeSubmodule("libs/child", 0, 0)], WithoutGitDirectory(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken)));

        RunInSubmodule("switch", "--quiet", "-c", "local");
        CommitInSubmodule("On a branch");
        RunInSubmodule("switch", "--quiet", "--detach", "origin/HEAD");
        CommitInSubmodule("On the detached HEAD");
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "stashed");
        RunInSubmodule("stash", "--quiet");
        File.WriteAllText(Path.Combine(_submodule, "child.txt"), "stashed again");
        RunInSubmodule("stash", "--quiet");
        _repo.Run("-C", _path, "commit", "--quiet", "-am", "Move the submodule");

        Assert.Equal(0, await _reader.CountChangesAsync(_path, TestContext.Current.CancellationToken));
        Assert.Equal([new WorktreeSubmodule("libs/child", 2, 2)], WithoutGitDirectory(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken)));
        // git refuses here, and only "--force" deletes the submodule.
        await Assert.ThrowsAsync<GitException>(() => new WorktreeOps(_repo.Runner).RemoveAsync(_repo.RepoPath, _path, force: false, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SubmoduleThatTheBranchNoLongerHas_IsStillShown()
    {
        InitializeSubmodule();
        _repo.Run("-C", _path, "rm", "--quiet", "libs/child");
        _repo.Run("-C", _path, "commit", "--quiet", "-m", "Remove the submodule");

        Assert.Equal("libs/child", Assert.Single(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken)).Path);
    }

    [Fact]
    public async Task RepositoryAddedAsASubmoduleWithItsOwnGitFolder_IsShown()
    {
        _repo.Run("clone", "--quiet", _child.RepoPath, Path.Combine(_path, "own"));
        _repo.Run("-C", _path, "add", "own");

        Assert.Equal([new WorktreeSubmodule("own", 0, 0)], WithoutGitDirectory(await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken)));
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
            Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
            File.Delete(Path.Combine(_path, ".git"));
            Assert.Equal(
                [new WorktreeSubmodule(Path.GetFullPath(_submodule), 1, 0)],
                WithoutGitDirectory(await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath, TestContext.Current.CancellationToken)));
            return;
        }

        TestDirectory.Delete(_path);
        Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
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

        Assert.Empty(await _reader.ReadLostPruneSubmodulesAsync(clone, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task IgnoredFiles_GiveAFileBeforeAFolder()
    {
        Assert.Null(await _reader.ReadIgnoredExampleAsync(_path, TestContext.Current.CancellationToken));

        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), "build/\n.env\n");
        Directory.CreateDirectory(Path.Combine(_path, "build"));
        File.WriteAllText(Path.Combine(_path, "build", "out.txt"), "out");
        Assert.Equal("build/", await _reader.ReadIgnoredExampleAsync(_path, TestContext.Current.CancellationToken));

        File.WriteAllText(Path.Combine(_path, "libs", ".env"), "secret");
        File.WriteAllText(Path.Combine(_path, "libs", "new.txt"), "new");
        Assert.Equal("libs/.env", await _reader.ReadIgnoredExampleAsync(_path, TestContext.Current.CancellationToken));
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
        var shown = await _reader.ReadSubmodulesAsync(_repo.RepoPath, _path, TestContext.Current.CancellationToken);
        if (change == "commit")
        {
            CommitInSubmodule("Late");
        }
        else if (change == "file")
        {
            File.WriteAllText(Path.Combine(_path, "new.txt"), "late");
        }

        var error = await Record.ExceptionAsync(() => _reader.ThrowIfChangedAsync(_repo.RepoPath, _path, shown, changesConfirmed ? (1, 1) : (0, 0), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(refused, error is InvalidOperationException);
        Assert.True(error is null || error.Message.StartsWith("Nothing was deleted. ", StringComparison.Ordinal), error?.Message);
    }

    private static IReadOnlyList<WorktreeSubmodule> WithoutGitDirectory(IReadOnlyList<WorktreeSubmodule> submodules) =>
        submodules.Select(submodule => submodule with { GitDirectory = null }).ToList();

    private void MoveCheckoutGitEntry()
    {
        var git = Path.Combine(_submodule, ".git");
        var saved = Path.Combine(_repo.RepoPath, ".git", "saved-submodule");
        if (Directory.Exists(git))
        {
            Directory.Move(git, saved);
        }
        else
        {
            File.Move(git, saved);
        }
    }

    private void InitializeSubmodule() => _repo.Run("-C", _path, "submodule", "--quiet", "update", "--init");

    private void CommitInSubmodule(string message) =>
        RunInSubmodule("commit", "--quiet", "--allow-empty", "-m", message);

    private void RunInSubmodule(params string[] arguments) =>
        _repo.Run(["-C", _submodule, "-c", "user.name=Test", "-c", "user.email=test@example.com", .. arguments]);
}
