using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

// "git apply" deletes the file and then writes the new one. When the second step fails, the other edits must survive.
[Trait("Category", "Integration")]
public sealed class PartialDiscardFailureGitTests : IDisposable
{
    private const string Name = "d/a.txt";

    private readonly TempRepo _repo = new();
    private string _root;

    public PartialDiscardFailureGitTests()
    {
        _root = _repo.RepoPath;
        SharedStart.CopyTo(_repo, nameof(PartialDiscardFailureGitTests), repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.Run("config", "filter.x.clean", "cat");
            repo.Run("config", "filter.x.smudge", "cat");
            repo.Run("config", "filter.x.required", "true");
            repo.WriteFile(".gitattributes", $"{Name} filter=x\n");
            repo.WriteFile(Name, Content("line 2", "line 36"));
            repo.WriteFile("d/other.txt", "other");
            repo.Commit("Base");
        });
        Edit();
    }

    public void Dispose()
    {
        FolderAccess.Reset(Path.Combine(_repo.RepoPath, "d"));
        FolderAccess.Reset(Path.Combine(_repo.RepoPath, ".git"));
        _repo.Dispose();
    }

    [Fact]
    public async Task FilterFails_PutsTheFileBack()
    {
        var before = File.ReadAllBytes(FullPath);
        SetSmudge("false");

        var error = await FailAsync();

        Assert.StartsWith($"Nothing was discarded. '{Name}' is as it was before the discard.\n", error.Message);
        Assert.Equal(before, File.ReadAllBytes(FullPath));
        Assert.Empty(Copies(".git"));
        var backup = Assert.Single(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(BackupKind.Discard, backup.Kind);
        Assert.Equal(Edited, _repo.Run("show", $"{backup.RefName}:{Name}").StandardOutput);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_repo.RepoPath, ".git"), "woodpile-backup-*"));
    }

    [Fact]
    public async Task FilterFails_KeepsTheModeOfTheFile()
    {
        SetMode(FullPath);
        SetSmudge("false");

        await FailAsync();

        AssertMode(FullPath);
        Assert.Equal(Edited, File.ReadAllText(FullPath));
        Assert.Empty(Copies(".git"));
    }

    [NeedsFact(MachineAbility.DenyNewFile)]
    public async Task FolderDeniesNewFiles_KeepsTheCopyAndNamesIt()
    {
        var file = await ReadDiffAsync();
        FolderAccess.DenyCreate(Path.Combine(_root, "d"));

        var error = await FailAsync(file);

        Assert.False(File.Exists(FullPath));
        AssertCopyIsNamed(error, ".git");
    }

    [Fact]
    public async Task AnotherProgramWritesTheFile_KeepsBoth()
    {
        // The filter runs between the two steps of git.
        SetSmudge($"printf other > {Name}; false");

        var error = await FailAsync();

        Assert.Equal("other", File.ReadAllText(FullPath));
        AssertCopyIsNamed(error, ".git");
    }

    [Fact]
    public async Task LinkedWorktree_KeepsTheCopyInItsOwnGitFolder()
    {
        _root = Path.Combine(_repo.RepoPath, "linked");
        _repo.Run("worktree", "add", "--quiet", "--detach", _root);
        Edit();
        SetSmudge($"printf other > {Name}; false");

        var error = await FailAsync();

        AssertCopyIsNamed(error, ".git/worktrees/linked");
    }

    [NeedsFact(MachineAbility.DenyNewFolder)]
    public async Task BackupFails_StopsBeforeGitRuns()
    {
        var file = await ReadDiffAsync();
        FolderAccess.DenyCreate(Path.Combine(_root, ".git"));

        var error = await FailAsync(file);

        Assert.StartsWith($"Nothing was discarded. The edits in '{Name}' could not be backed up first.\n", error.Message);
        Assert.Equal(Edited, File.ReadAllText(FullPath));
    }

    [NeedsFact(MachineAbility.DenyNewFolder)]
    public async Task CopyFails_StopsBeforeGitRuns()
    {
        FolderAccess.DenyCreate(Path.Combine(_root, ".git"));

        var error = await Assert.ThrowsAsync<DiscardException>(() => WorktreeFileCopy.ProtectAsync(
            _repo.Runner,
            _root,
            Name,
            () => Task.FromException(new InvalidOperationException("git ran")),
            CancellationToken.None));

        Assert.StartsWith($"Nothing was discarded. '{Name}' could not be copied to the git folder first.\n", error.Message);
        Assert.Equal(Edited, File.ReadAllText(FullPath));
    }

    [Fact]
    public async Task DeletedFile_FilterFails_LeavesNoEmptyFile()
    {
        File.Delete(FullPath);
        SetSmudge("false");

        var error = await FailAsync();

        Assert.StartsWith("Nothing was discarded.", error.Message);
        Assert.False(File.Exists(FullPath));
    }

    [Fact]
    public async Task CancelAfterTheCopy_FinishesTheDiscardAndDeletesTheCopy()
    {
        using var cancellation = new CancellationTokenSource();
        var file = await ReadDiffAsync();
        var copiesDuringGit = 0;

        await new PartialChangeOps(_repo.Runner).DiscardAsync(
            _root,
            file,
            [PatchBuilder.WholeHunk(file, 0)],
            _ =>
            {
                copiesDuringGit = Math.Max(copiesDuringGit, Copies(".git").Count);
                cancellation.Cancel();
            },
            cancellation.Token);

        Assert.Equal(Content("line 2", "OTHER EDIT"), File.ReadAllText(FullPath));
        Assert.Equal(1, copiesDuringGit);
        Assert.Empty(Copies(".git"));
    }

    [Fact]
    public void GitLeftNoFile_PutsTheFileBackWithItsMode()
    {
        SetMode(FullPath);
        using var copy = WorktreeFileCopy.Create(FullPath, Path.Combine(_root, ".git"));
        File.SetAttributes(FullPath, FileAttributes.Normal);
        File.Delete(FullPath);

        Assert.True(copy.TryPutBack());

        Assert.Equal(Edited, File.ReadAllText(FullPath));
        AssertMode(FullPath);
        Assert.Empty(Copies(".git"));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(false)]
    [InlineData(true)]
    public void SymbolicLink_IsPutBackAndNeverWrittenThrough(bool replacedByALink)
    {
        var target = Path.Combine(_root, "target.txt");
        File.WriteAllText(target, string.Empty);
        var path = Path.Combine(_root, "link");
        if (replacedByALink)
        {
            File.WriteAllText(path, "work");
        }
        else
        {
            File.CreateSymbolicLink(path, "target.txt");
        }

        using var copy = WorktreeFileCopy.Create(path, Path.Combine(_root, ".git"));
        File.Delete(path);
        if (replacedByALink)
        {
            File.CreateSymbolicLink(path, "target.txt");
        }

        Assert.Equal(!replacedByALink, copy.TryPutBack());
        Assert.Equal(replacedByALink, File.Exists(copy.CopyPath));
        Assert.Equal("target.txt", new FileInfo(path).LinkTarget);
        Assert.Equal(string.Empty, File.ReadAllText(target));
    }

    private static string Edited => Content("DISCARD ME", "OTHER EDIT");

    private string FullPath => Path.Combine(_root, "d", "a.txt");

    private static string Content(string second, string late) =>
        string.Concat(Enumerable.Range(1, 40).Select(number => (number switch { 2 => second, 36 => late, _ => $"line {number}" }) + "\n"));

    private void Edit() => File.WriteAllText(FullPath, Edited);

    private void SetSmudge(string command) => _repo.Run("config", "filter.x.smudge", command);

    private static void SetMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void AssertMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
    }

    private List<string> Copies(string gitFolder) =>
        Directory.EnumerateDirectories(Path.Combine(_repo.RepoPath, gitFolder), "woodpile-discard-*")
            .SelectMany(Directory.EnumerateFiles)
            .ToList();

    private void AssertCopyIsNamed(DiscardException error, string gitFolder)
    {
        var copy = Assert.Single(Copies(gitFolder));
        Assert.Equal(Edited, File.ReadAllText(copy));
        Assert.StartsWith($"The discard failed, and '{Name}' is not as before.", error.Message);
        var named = error.Message.Split('\n')[1];
        Assert.True(Path.IsPathFullyQualified(named));
        Assert.Equal(Edited, File.ReadAllText(named));
        Assert.Equal(Path.GetFileName(Path.GetDirectoryName(copy)), Path.GetFileName(Path.GetDirectoryName(named)));
        if (gitFolder == ".git")
        {
            Assert.Equal(Name, Assert.Single(DiscardCopyOps.Read(Path.Combine(_repo.RepoPath, gitFolder))).RelativePath);
        }
    }

    private async Task<DiffFile> ReadDiffAsync() =>
        Assert.Single(await new DiffParser(_repo.Runner).ReadWorkingDiffAsync(_root, Name, staged: false));

    private async Task<DiscardException> FailAsync(DiffFile? file = null)
    {
        file ??= await ReadDiffAsync();
        return await Assert.ThrowsAsync<DiscardException>(
            () => new PartialChangeOps(_repo.Runner).DiscardAsync(_root, file, [PatchBuilder.WholeHunk(file, 0)]));
    }
}
