using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Search;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class SnapshotOpsGitTests : IDisposable
{
    private const long Limit = 1024;

    private readonly TempRepo _repo = new();
    private readonly SnapshotOps _snapshots;

    public SnapshotOpsGitTests()
    {
        _snapshots = new SnapshotOps(_repo.Runner);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string GitDir => Path.Combine(_repo.RepoPath, ".git");

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Create_SavesAllUnsavedWorkAndChangesNothing()
    {
        _repo.WriteFile(".gitignore", "*.log\n");
        _repo.WriteFile("staged.txt", "old\n");
        _repo.WriteFile("both.txt", "old\n");
        _repo.WriteFile("unstaged.txt", "old\n");
        _repo.WriteFile("deleted.txt", "old\n");
        _repo.WriteFile("same.txt", "same\n");
        _repo.Commit("First");
        _repo.WriteFile("staged.txt", "staged\n");
        _repo.WriteFile("both.txt", "index\n");
        _repo.Run("add", "staged.txt", "both.txt");
        _repo.WriteFile("both.txt", "work\n");
        _repo.WriteFile("unstaged.txt", "work\n");
        _repo.WriteFile("папка/new [1] file.txt", "new\n");
        _repo.WriteFile("ignored.log", "log\n");
        File.Delete(PathOf("deleted.txt"));
        var before = ReadRepositoryState();

        var snapshot = await SaveAsync();

        Assert.Equal(before, ReadRepositoryState());
        Assert.Equal("staged\n", Show(snapshot, "staged.txt"));
        Assert.Equal("work\n", Show(snapshot, "both.txt"));
        Assert.Equal("work\n", Show(snapshot, "unstaged.txt"));
        Assert.Equal("new\n", Show(snapshot, "папка/new [1] file.txt"));
        Assert.Equal(
            [".gitignore", "both.txt", "same.txt", "staged.txt", "unstaged.txt", "папка/new [1] file.txt"],
            _repo.Run("ls-tree", "-r", "--name-only", "-z", snapshot.Sha).StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(5, snapshot.FileCount);
        Assert.Equal(
            $"{_repo.Run("rev-parse", "HEAD").StandardOutput.Trim()} Woodpile <woodpile@localhost>",
            _repo.Run("log", "-1", "--format=%P %an <%ae>", snapshot.Sha).StandardOutput.Trim());
        var listed = Assert.Single(await _snapshots.ListAsync(_repo.RepoPath, Token));
        Assert.Equal((snapshot.RefName, snapshot.Sha, snapshot.TreeSha, snapshot.Branch), (listed.RefName, listed.Sha, listed.TreeSha, listed.Branch));
        AssertNoTempFiles();
    }

    [Fact]
    public async Task Create_WithoutNewWork_MakesNoSnapshot()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        Assert.Null((await CreateAsync()).Snapshot);

        _repo.WriteFile("a.txt", "two\n");
        Assert.NotNull((await CreateAsync()).Snapshot);
        Assert.Null((await CreateAsync()).Snapshot);

        _repo.WriteFile("a.txt", "three\n");
        Assert.NotNull((await CreateAsync()).Snapshot);
        Assert.Equal(2, (await _snapshots.ListAsync(_repo.RepoPath, Token)).Count);
    }

    [Fact]
    public async Task Create_WithAKnownState_SavesNothing()
    {
        _repo.WriteFile("a.txt", "one\n");
        var first = await CreateAsync(SnapshotKind.Auto);
        await _snapshots.DeleteAsync(_repo.RepoPath, [first.Snapshot!], Token);

        var second = await _snapshots.CreateAsync(_repo.RepoPath, GitDir, SnapshotKind.Auto, Limit, first.State, Token);
        _repo.WriteFile("a.txt", "longer\n");
        var third = await _snapshots.CreateAsync(_repo.RepoPath, GitDir, SnapshotKind.Auto, Limit, second.State, Token);

        Assert.Null(second.Snapshot);
        Assert.NotNull(third.Snapshot);
    }

    [Fact]
    public async Task Create_WithoutCommits_HasNoParent()
    {
        Assert.Null((await CreateAsync()).Snapshot);
        _repo.WriteFile("a.txt", "work\n");

        var snapshot = await SaveAsync();

        Assert.Equal(string.Empty, _repo.Run("log", "-1", "--format=%P", snapshot.Sha).StandardOutput.Trim());
        Assert.Equal(["a.txt"], await _snapshots.ReadFilesAsync(_repo.RepoPath, snapshot, Token));
        Assert.False(File.Exists(Path.Combine(GitDir, "index")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_InAConflict_KeepsTheConflict(bool rebase)
    {
        MakeConflict(rebase);
        var before = ReadRepositoryState();

        var snapshot = await SaveAsync();

        Assert.Equal(before, ReadRepositoryState());
        Assert.Contains("<<<<<<<", Show(snapshot, "a.txt"));
        Assert.Equal(rebase, Directory.Exists(Path.Combine(GitDir, "rebase-merge")));
        Assert.Equal(!rebase, File.Exists(Path.Combine(GitDir, "MERGE_HEAD")));
        Assert.Equal(rebase ? "detached" : "main", snapshot.Branch);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RestoreAsync(snapshot));
        Assert.Equal(RewriteOps.UnfinishedOperationMessage, error.Message);
    }

    [Fact]
    public async Task Create_InAConflictWithALargeFile_StillSavesTheOtherFiles()
    {
        MakeConflict(rebase: false);
        _repo.WriteFile("a.txt", new string('x', 2000));
        _repo.WriteFile("new.txt", "new\n");

        var snapshot = await SaveAsync();

        Assert.Equal(["a.txt"], snapshot.SkippedFiles);
        Assert.Equal(["new.txt"], await _snapshots.ReadFilesAsync(_repo.RepoPath, snapshot, Token));
    }

    [Fact]
    public async Task LargeFile_IsNotStoredAndARestoreDoesNotTouchIt()
    {
        _repo.WriteFile("tracked.bin", "small");
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("tracked.bin", new string('t', 2000));
        _repo.WriteFile("new.bin", new string('n', 2000));
        _repo.WriteFile("a.txt", "two\n");

        var snapshot = await SaveAsync();

        Assert.Equal(["new.bin", "tracked.bin"], snapshot.SkippedFiles.Order(StringComparer.Ordinal));
        Assert.Equal(["new.bin", "tracked.bin"], Assert.Single(await _snapshots.ListAsync(_repo.RepoPath, Token)).SkippedFiles.Order(StringComparer.Ordinal));
        var blob = _repo.Run("hash-object", "--no-filters", "new.bin").StandardOutput.Trim();
        Assert.False(File.Exists(Path.Combine(GitDir, "objects", blob[..2], blob[2..])));

        _repo.WriteFile("a.txt", "three\n");
        await RestoreAsync(snapshot);

        Assert.Equal("two\n", Read("a.txt"));
        Assert.Equal(new string('t', 2000), Read("tracked.bin"));
        Assert.Equal(new string('n', 2000), Read("new.bin"));
    }

    [Fact]
    public async Task Create_WithAFileThatCannotBeRead_SavesTheOthers()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows locks an open file.");
        _repo.WriteFile("locked.txt", "locked\n");
        _repo.WriteFile("a.txt", "work\n");
        using var locked = new FileStream(PathOf("locked.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var snapshot = await SaveAsync();

        Assert.Equal(["locked.txt"], snapshot.SkippedFiles);
        Assert.Equal("work\n", Show(snapshot, "a.txt"));
    }

    [Fact]
    public async Task Create_WithAnIndexLock_ChangesNothing()
    {
        _repo.WriteFile("a.txt", "work\n");
        File.WriteAllText(Path.Combine(GitDir, "index.lock"), "foreign");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync());

        Assert.Equal(SnapshotOps.LockedMessage, error.Message);
        Assert.Equal("foreign", File.ReadAllText(Path.Combine(GitDir, "index.lock")));
        Assert.Empty(await _snapshots.ListAsync(_repo.RepoPath, Token));
        AssertNoTempFiles();
    }

    [Fact]
    public async Task Create_ThatFails_LeavesNoTempFileAndNoChange()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "two\n");
        var index = Path.Combine(GitDir, "index");
        var bytes = File.ReadAllBytes(index);
        File.WriteAllText(index, "broken");

        await Assert.ThrowsAnyAsync<Exception>(() => CreateAsync());

        Assert.Equal("broken", File.ReadAllText(index));
        File.WriteAllBytes(index, bytes);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _snapshots.CreateAsync(_repo.RepoPath, GitDir, SnapshotKind.Manual, Limit, cancellationToken: cancelled.Token));
        Assert.Empty(await _snapshots.ListAsync(_repo.RepoPath, Token));
        AssertNoTempFiles();
    }

    [Theory]
    [InlineData("note.")]
    [InlineData("note ")]
    [InlineData("nul")]
    [InlineData("Aux.txt")]
    public async Task NameThatWindowsReadsAsAnotherFile_IsSkipped(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows changes such names.");
        _repo.WriteFile("note", "old\n");
        _repo.Commit("First");
        _repo.WriteFile("work.txt", "work\n");
        var special = @"\\?\" + PathOf(name);
        File.WriteAllText(special, "special\n");
        try
        {
            var snapshot = await SaveAsync();

            Assert.Equal([name], snapshot.SkippedFiles);
            Assert.Equal(["work.txt"], await _snapshots.ReadFilesAsync(_repo.RepoPath, snapshot, Token));
        }
        finally
        {
            File.Delete(special);
        }
    }

    [Theory]
    [InlineData("Name.txt", "name.txt")]
    [InlineData("name.txt", "Name.txt")]
    public async Task Restore_AfterAStagedCaseRename_WritesTheFileOnce(string oldName, string newName)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs a file system that ignores letter case.");
        _repo.WriteFile(oldName, "old\n");
        _repo.Commit("First");
        _repo.Run("mv", oldName, newName);
        _repo.WriteFile(newName, "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile(newName, "later\n");

        var result = await _snapshots.RestoreAsync(_repo.RepoPath, GitDir, snapshot, Limit, Token);

        Assert.Equal(1, result.FileCount);
        Assert.Equal([newName], await _snapshots.ReadFilesAsync(_repo.RepoPath, snapshot, Token));
        Assert.Equal("work\n", File.ReadAllText(PathOf(newName)));
    }

    [Fact]
    public async Task Restore_WithAJunction_RestoresTheOtherFiles()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions exist only on Windows.");
        _repo.WriteFile("a.txt", "old\n");
        _repo.Commit("First");
        var target = Directory.CreateDirectory(Path.Combine(GitDir, "junction-target")).FullName;
        File.WriteAllText(Path.Combine(target, "inside.txt"), "inside\n");
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{PathOf("link")}\" \"{target}\"") { CreateNoWindow = true })!)
        {
            await process.WaitForExitAsync(Token);
        }

        _repo.WriteFile("a.txt", "work\n");
        _repo.WriteFile("z.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile("z.txt", "later\n");

        try
        {
            await _snapshots.RestoreAsync(_repo.RepoPath, GitDir, snapshot, Limit, Token);

            Assert.Equal("work\n", File.ReadAllText(PathOf("z.txt")));
            Assert.Equal(["link/inside.txt"], snapshot.SkippedFiles);
            Assert.Equal("inside\n", File.ReadAllText(PathOf("link/inside.txt")));
        }
        finally
        {
            if (Directory.Exists(PathOf("link")))
            {
                Directory.Delete(PathOf("link"));
            }
        }
    }

    [Fact]
    public async Task Create_LeavesSubmodulesAndNestedRepositoriesAlone()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.Run("init", "--quiet", "nested");
        _repo.Run("-C", "nested", "config", "core.fsmonitor", "false");
        _repo.WriteFile("nested/inner.txt", "inner\n");
        _repo.Run("update-index", "--add", "--cacheinfo", $"160000,{head},sub");
        Directory.CreateDirectory(PathOf("sub"));
        _repo.WriteFile("a.txt", "two\n");

        var snapshot = await SaveAsync();

        Assert.Equal(["a.txt", "sub"], _repo.Run("ls-tree", "-r", "--name-only", snapshot.Sha).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(["a.txt"], await _snapshots.ReadFilesAsync(_repo.RepoPath, snapshot, Token));
    }

    [Fact]
    public async Task Create_InALinkedWorktree_UsesItsOwnIndex()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.Run("worktree", "add", "--quiet", "-b", "side", ".worktrees/side");
        var folder = PathOf(".worktrees/side");
        var session = await RepoSession.OpenAsync(_repo.Runner, folder, cancellationToken: Token);
        _repo.WriteFile(".worktrees/side/a.txt", "side\n");

        var result = await _snapshots.CreateAsync(session.RepoPath, session.GitDir, SnapshotKind.Manual, Limit, cancellationToken: Token);

        Assert.Equal("side", result.Snapshot!.Branch);
        Assert.Equal("side\n", Show(result.Snapshot, "a.txt"));
        Assert.Equal(["a.txt"], await _snapshots.ReadFilesAsync(session.RepoPath, result.Snapshot, Token));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task Restore_KeepsTheExactBytes(string autocrlf)
    {
        _repo.Run("config", "core.autocrlf", autocrlf);
        _repo.WriteFile("a.txt", "one\r\ntwo\r\n");
        _repo.WriteFile("clean.txt", "clean\r\n");
        _repo.Commit("First");
        var mixed = "one\r\ntwo\nthree\r\nлюбой";
        _repo.WriteFile("a.txt", mixed);
        var snapshot = await SaveAsync();
        _repo.Run("checkout", "--quiet", "--", "a.txt");

        await RestoreAsync(snapshot);

        Assert.Equal(mixed, Read("a.txt"));
        Assert.Equal("clean\r\n", Read("clean.txt"));
    }

    [Fact]
    public async Task Restore_KeepsLaterFilesTheIndexAndCommittedWork()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.WriteFile("b.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "work\n");
        _repo.WriteFile("folder/new.txt", "new\n");
        var snapshot = await SaveAsync();
        _repo.Run("checkout", "--quiet", "--", "a.txt");
        Directory.Delete(PathOf("folder"), recursive: true);
        _repo.WriteFile("b.txt", "later commit\n");
        _repo.Commit("Second");
        _repo.WriteFile("later.txt", "later\n");
        _repo.WriteFile("b.txt", "later work\n");
        _repo.Run("add", "b.txt");
        var index = _repo.Run("ls-files", "--stage").StandardOutput;

        var result = await RestoreAsync(snapshot);

        Assert.Equal(2, result.FileCount);
        Assert.Equal("work\n", Read("a.txt"));
        Assert.Equal("new\n", Read("folder/new.txt"));
        Assert.Equal("later work\n", Read("b.txt"));
        Assert.Equal("later\n", Read("later.txt"));
        Assert.Equal(index, _repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal(SnapshotKind.Safety, result.Safety.Kind);
        Assert.Equal("later\n", Show(result.Safety, "later.txt"));
    }

    [Fact]
    public async Task Restore_OfTheSafetySnapshot_BringsBackAFileThatWasEqualToHead()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.Run("checkout", "--quiet", "--", "a.txt");

        var result = await RestoreAsync(snapshot);
        await RestoreAsync(result.Safety);

        Assert.Equal("one\n", Read("a.txt"));
    }

    [Theory]
    [InlineData("large")]
    [InlineData("ignored")]
    [InlineData("assume-unchanged")]
    public async Task Restore_SavesACurrentFileThatASnapshotNormallySkips(string reason)
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        var path = reason == "ignored" ? "new.txt" : "a.txt";
        _repo.WriteFile(path, "work\n");
        var snapshot = await SaveAsync();
        var current = reason == "large" ? new string('x', 2000) : "newer\n";
        if (reason == "ignored")
        {
            Directory.CreateDirectory(Path.Combine(GitDir, "info"));
            File.WriteAllText(Path.Combine(GitDir, "info", "exclude"), "new.txt\n");
        }
        else if (reason == "assume-unchanged")
        {
            _repo.Run("update-index", "--assume-unchanged", "a.txt");
        }

        _repo.WriteFile(path, current);

        var result = await RestoreAsync(snapshot);

        Assert.Equal("work\n", Read(path));
        Assert.Equal(current, Show(result.Safety, path));
        Assert.Contains(path, await _snapshots.ReadFilesAsync(_repo.RepoPath, result.Safety, Token));
    }

    [Fact]
    public async Task Restore_WithAFolderInTheWay_ChangesNothing()
    {
        _repo.WriteFile("a.txt", "work\n");
        _repo.WriteFile("b.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile("a.txt", "newer\n");
        File.Delete(PathOf("b.txt"));
        _repo.WriteFile("b.txt/inner.txt", "inner\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() => RestoreAsync(snapshot));

        Assert.Equal("newer\n", Read("a.txt"));
        Assert.Equal("inner\n", Read("b.txt/inner.txt"));
        Assert.Single(await _snapshots.ListAsync(_repo.RepoPath, Token));
    }

    [Fact]
    public async Task Restore_WithoutASafetySnapshot_ChangesNothing()
    {
        _repo.WriteFile("a.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile("a.txt", "newer\n");
        File.WriteAllText(Path.Combine(GitDir, "index.lock"), string.Empty);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RestoreAsync(snapshot));

        Assert.StartsWith("Nothing was restored.", error.Message);
        Assert.Equal("newer\n", Read("a.txt"));
    }

    [Fact]
    public async Task Restore_WhenAFileChangesAfterTheSafetySnapshot_StopsBeforeIt()
    {
        _repo.WriteFile("a.txt", "work\n");
        _repo.WriteFile("b.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile("a.txt", "newer\n");
        _snapshots.BeforeRestoreWriteForTests = () => _repo.WriteFile("b.txt", "typed during the restore\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RestoreAsync(snapshot));

        Assert.Equal("typed during the restore\n", Read("b.txt"));
        Assert.StartsWith("The restore is not complete. 1 of 2 files were restored.", error.Message);
        var safety = (await _snapshots.ListAsync(_repo.RepoPath, Token)).Single(item => item.Kind == SnapshotKind.Safety);
        Assert.Contains(safety.ShortSha, error.Message);
        Assert.Equal("newer\n", Show(safety, "a.txt"));
    }

    [Fact]
    public async Task LinkAndExecutableFile_SurviveARestore()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs links and file modes.");
        _repo.WriteFile("run.sh", "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(PathOf("run.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.CreateSymbolicLink(PathOf("link"), "run.sh");
        var snapshot = await SaveAsync();
        File.Delete(PathOf("link"));
        File.Delete(PathOf("run.sh"));

        await RestoreAsync(snapshot);

        Assert.Equal("run.sh", new FileInfo(PathOf("link")).LinkTarget);
        Assert.Contains("100755 blob", _repo.Run("ls-tree", snapshot.Sha, "run.sh").StandardOutput);
        Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(PathOf("run.sh")).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task Restore_WithALinkToAFolder_RestoresTheOtherFiles()
    {
        Directory.CreateDirectory(PathOf("folder"));
        try
        {
            Directory.CreateSymbolicLink(PathOf("link"), "folder");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This user cannot make symbolic links.");
        }

        _repo.Run("config", "core.symlinks", "true");
        _repo.WriteFile("z.txt", "work\n");
        var snapshot = await SaveAsync();
        _repo.WriteFile("z.txt", "later\n");

        await RestoreAsync(snapshot);

        Assert.Equal("work\n", Read("z.txt"));
        Assert.Equal("folder", new DirectoryInfo(PathOf("link")).LinkTarget);
    }

    [Fact]
    public async Task Delete_RemovesOnlyTheChosenSnapshot()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.Run("update-ref", "refs/woodpile/backup/20200101-000000-main", "HEAD");
        _repo.WriteFile("a.txt", "two\n");
        var first = await SaveAsync();
        _repo.WriteFile("a.txt", "three\n");
        var second = await SaveAsync();

        await _snapshots.DeleteAsync(_repo.RepoPath, [first], Token);

        Assert.Equal(second.Sha, Assert.Single(await _snapshots.ListAsync(_repo.RepoPath, Token)).Sha);
        Assert.NotEmpty(_repo.Run("for-each-ref", "refs/woodpile/backup").StandardOutput);
        await Assert.ThrowsAsync<ArgumentException>(
            () => _snapshots.DeleteAsync(_repo.RepoPath, [second with { RefName = "refs/heads/main" }], Token));
    }

    [Fact]
    public async Task Snapshots_AreNotPartOfThePathIndex()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("unsaved.txt", "work\n");
        await SaveAsync();

        Assert.Equal(1, await new PathIndexBuilder(_repo.Runner).CountCommitsAsync(_repo.RepoPath, Token));
    }

    private void MakeConflict(bool rebase)
    {
        _repo.WriteFile("a.txt", "base\n");
        _repo.Commit("First");
        _repo.Run("branch", "-M", "main");
        _repo.Run("checkout", "--quiet", "-b", "other");
        _repo.WriteFile("a.txt", "other\n");
        _repo.Commit("Other");
        _repo.Checkout("main");
        _repo.WriteFile("a.txt", "main\n");
        _repo.Commit("Main");
        Assert.ThrowsAny<Exception>(() => _repo.Run(rebase ? "rebase" : "merge", "other"));
    }

    private string ReadRepositoryState()
    {
        var files = Directory.EnumerateFiles(_repo.RepoPath, "*", SearchOption.AllDirectories)
            .Where(path => !path.StartsWith(GitDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => $"{path} {File.GetLastWriteTimeUtc(path):O} {Convert.ToHexString(File.ReadAllBytes(path))}");
        var index = Path.Combine(GitDir, "index");
        return new StringBuilder()
            .AppendJoin('\n', files)
            .Append(File.GetLastWriteTimeUtc(index).ToString("O"))
            .Append(Convert.ToHexString(File.ReadAllBytes(index)))
            .Append(File.ReadAllText(Path.Combine(GitDir, "HEAD")))
            .ToString();
    }

    private void AssertNoTempFiles() =>
        Assert.Empty(Directory.GetFiles(GitDir, "woodpile-*"));

    private Task<SnapshotResult> CreateAsync(SnapshotKind kind = SnapshotKind.Manual) =>
        _snapshots.CreateAsync(_repo.RepoPath, GitDir, kind, Limit, cancellationToken: Token);

    private async Task<WorktreeSnapshot> SaveAsync() => (await CreateAsync()).Snapshot!;

    private Task<SnapshotRestoreResult> RestoreAsync(WorktreeSnapshot snapshot) =>
        _snapshots.RestoreAsync(_repo.RepoPath, GitDir, snapshot, Limit, Token);

    private string PathOf(string path) => Path.Combine(_repo.RepoPath, path.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string path) => File.ReadAllText(PathOf(path));

    private string Show(WorktreeSnapshot snapshot, string path) =>
        _repo.Run("cat-file", "blob", $"{snapshot.Sha}:{path}").StandardOutput;
}
