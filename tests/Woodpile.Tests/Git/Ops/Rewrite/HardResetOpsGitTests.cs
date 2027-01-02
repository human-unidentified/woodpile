using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
[SuppressMessage("Design", "CA1001", Justification = "xUnit calls IAsyncLifetime.DisposeAsync, which disposes the repository.")]
public sealed class HardResetOpsGitTests : IAsyncLifetime
{
    private const string Mine = "mine\n";

    private readonly TempRepo _repo = new();
    private readonly FakeBin _bin = new();
    private HardResetOps _operations = null!;

    public async ValueTask InitializeAsync()
    {
        SharedStart.CopyTo(_repo, nameof(HardResetOpsGitTests), repo =>
        {
            repo.WriteFile(".gitignore", "*.local\nbuild/\n");
            repo.WriteFile("kept.txt", "one\n");
            repo.WriteFile("dir/tracked.txt", "one\n");
            repo.Commit("Base");
        });
        _operations = new HardResetOps(await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath), _bin);
    }

    public ValueTask DisposeAsync()
    {
        _repo.Dispose();
        return ValueTask.CompletedTask;
    }

    // Each case: the target commit has "target". The user has the file "disk", and git has no copy of it.
    [Theory]
    [InlineData("new.txt", "new.txt", "new.txt", "new.txt")]
    [InlineData("папка/a [1].txt", "папка/a [1].txt", "папка/a [1].txt", "a [1].txt")]
    [InlineData("app.local", "app.local", "app.local", "app.local")]
    [InlineData("build/out.txt", "build/out.txt", "build/out.txt", "out.txt")]
    [InlineData("sub/new.txt", "sub", "sub", "sub")]
    [InlineData("sub/deep/new.txt", "sub", "sub", "sub")]
    [InlineData("thing", "thing/a/b.txt", "thing/", "thing/a/b.txt")]
    [InlineData("build", "build/a/b.txt", "build/", "build/a/b.txt")]
    [InlineData("thing", "thing/.git/config", "thing/", "thing/.git/config")]
    [InlineData("nested/new.txt", "nested/new.txt", "nested/new.txt", "new.txt")]
    public async Task FileThatTheCommitOverwrites_IsNamedAndGoesToTheBin(string target, string disk, string named, string inBin)
    {
        var commit = CommitAndGoBack(target);
        if (target == "nested/new.txt")
        {
            _repo.Run("init", "--quiet", "nested");
        }

        _repo.WriteFile(disk, Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        Assert.Equal([named], scan.Files);
        Assert.Null(scan.Refusal);
        Assert.Equal(Mine, Read(disk));

        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(Mine, _bin.Files[inBin]);
        Assert.Equal("target\n", Read(target));
        Assert.Equal(commit, Sha("HEAD"));
        Assert.Single(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NewFileThatTheConfigHides_IsNamed()
    {
        var commit = CommitAndGoBack("new.txt", "late.txt");
        _repo.Run("config", "status.showUntrackedFiles", "no");
        _repo.WriteFile("new.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        Assert.Equal(["new.txt"], scan.Files);

        _repo.WriteFile("late.txt", Mine);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken));
        Assert.Equal(Mine, Read("late.txt"));
    }

    [Fact]
    public async Task FolderWithTrackedFiles_NamesOnlyTheNewFilesInIt()
    {
        var commit = CommitAndGoBack("dir", remove: "dir/tracked.txt");
        _repo.WriteFile("dir/new.txt", Mine);
        _repo.WriteFile("dir/env.local", Mine);
        _repo.WriteFile("dir/folder/x.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(["dir/env.local", "dir/folder/", "dir/new.txt"], scan.Files);
        Assert.Equal(["env.local", "folder/x.txt", "new.txt"], _bin.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("target\n", Read("dir"));
    }

    [Theory]
    [InlineData("kept.txt", "kept.txt/mine.txt", "kept.txt/")]
    [InlineData("dir/tracked.txt", "dir", "dir")]
    public async Task TrackedPathThatIsAnotherTypeOnDisk_IsNamed(string tracked, string disk, string named)
    {
        File.Delete(FullPath(tracked));
        if (disk == "dir")
        {
            Directory.Delete(FullPath("dir"));
        }

        _repo.WriteFile(disk, Mine);

        var scan = await _operations.ScanAsync("HEAD", TestContext.Current.CancellationToken);
        await _operations.ResetAsync("HEAD", scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal([named], scan.Files);
        Assert.Equal(Mine, Assert.Single(_bin.Files).Value);
        Assert.Equal("one\n", Read(tracked));
    }

    [Theory]
    [InlineData("rm")]
    [InlineData("add -N")]
    [InlineData("add -N, not in the commit")]
    public async Task FileThatTheIndexDoesNotHold_IsNamed(string how)
    {
        var commit = Sha("HEAD");
        if (how == "rm")
        {
            _repo.Run("rm", "--quiet", "--cached", "kept.txt");
        }
        else
        {
            commit = how == "add -N" ? CommitAndGoBack("new.txt") : commit;
            _repo.WriteFile("new.txt", Mine);
            _repo.Run("add", "-N", "new.txt");
        }

        var file = how == "rm" ? "kept.txt" : "new.txt";
        _repo.WriteFile(file, Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal([file], scan.Files);
        Assert.Equal(Mine, _bin.Files[file]);
    }

    [Fact]
    public async Task FilesThatTheResetLeavesAlone_AreNotNamedAndStay()
    {
        var commit = CommitAndGoBack("build/target.txt");
        _repo.WriteFile("new.txt", Mine);
        _repo.WriteFile("app.local", Mine);
        _repo.WriteFile("build/other.txt", Mine);
        _repo.WriteFile("kept.txt", "edited\n");

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Empty(scan.Files);
        Assert.Empty(_bin.Files);
        Assert.All(["new.txt", "app.local", "build/other.txt"], path => Assert.Equal(Mine, Read(path)));
        Assert.Equal("one\n", Read("kept.txt"));
    }

    [Theory]
    [InlineData("--cone")]
    [InlineData("--no-cone")]
    public async Task FilesOutsideTheSparseCheckout_AreNotNamedAndStay(string mode)
    {
        var commit = CommitAndGoBack("dir/new.txt", "outside/new.txt");
        _repo.Run("sparse-checkout", "set", mode, "dir");
        _repo.WriteFile("dir/new.txt", Mine);
        _repo.WriteFile("outside/new.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(["dir/new.txt"], scan.Files);
        Assert.False(scan.MayKeepSome);
        Assert.Equal("target\n", Read("dir/new.txt"));
        Assert.Equal(Mine, Read("outside/new.txt"));
    }

    [Fact]
    public async Task IntentToAddOutsideTheSparseCheckout_IsNamed()
    {
        var commit = CommitAndGoBack("outside/new.txt");
        _repo.Run("sparse-checkout", "set", "--cone", "dir");
        _repo.WriteFile("outside/new.txt", Mine);
        _repo.Run("add", "-N", "--sparse", "outside/new.txt");

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(["outside/new.txt"], scan.Files);
        Assert.Equal(Mine, _bin.Files["new.txt"]);
    }

    [Fact]
    public async Task SparseRulesThatGitCannotRead_NameTheFileAndSayThatGitMayKeepIt()
    {
        var commit = CommitAndGoBack("outside/new.txt");
        _repo.Run("sparse-checkout", "set", "--cone", "dir");
        File.Delete(FullPath(".git/info/sparse-checkout"));
        _repo.WriteFile("outside/new.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);

        Assert.Equal(["outside/new.txt"], scan.Files);
        Assert.True(scan.MayKeepSome);
    }

    [Fact]
    public async Task FolderInThePlaceOfATrackedFileThatTheCommitDoesNotHave_IsNotNamedAndStays()
    {
        _repo.WriteFile("later.txt", "one\n");
        _repo.Commit("Later");
        File.Delete(FullPath("later.txt"));
        _repo.WriteFile("later.txt/mine.txt", Mine);

        var scan = await _operations.ScanAsync("HEAD^", TestContext.Current.CancellationToken);
        await _operations.ResetAsync("HEAD^", scan.Files, TestContext.Current.CancellationToken);

        Assert.Empty(scan.Files);
        Assert.Equal(Mine, Read("later.txt/mine.txt"));
    }

    [Fact]
    public async Task SubmoduleInTheCommit_NamesAFileInItsPlaceButNotAFolder()
    {
        var head = Sha("HEAD");
        _repo.Run("update-index", "--add", "--cacheinfo", $"160000,{head},one");
        _repo.Run("update-index", "--add", "--cacheinfo", $"160000,{head},two");
        _repo.Run("commit", "--quiet", "-m", "Submodules");
        var commit = Sha("HEAD");
        _repo.Run("reset", "--quiet", "--hard", "HEAD^");
        TestDirectory.Delete(FullPath("one"));
        TestDirectory.Delete(FullPath("two"));
        _repo.WriteFile("one", Mine);
        _repo.WriteFile("two/new.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(["one"], scan.Files);
        Assert.Equal(Mine, Read("two/new.txt"));
    }

    [Fact]
    public async Task FileInThePlaceOfASubmodule_NamesTheFolderOfTheSubmodule()
    {
        var commit = CommitAndGoBack("lib");
        _repo.Run("init", "--quiet", "lib");
        _repo.Run("-C", "lib", "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Lib");
        _repo.Run("add", "lib");
        _repo.Run("commit", "--quiet", "-m", "Add lib");
        _repo.WriteFile("lib/new.txt", Mine);

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
        await _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken);

        Assert.Equal(["lib/"], scan.Files);
        Assert.Equal(Mine, _bin.Files["lib/new.txt"]);
        Assert.Contains("lib/.git/HEAD", _bin.Files.Keys);
    }

    [Fact]
    public async Task NameThatDiffersOnlyInTheCase_IsNamedOnADiskThatIgnoresTheCase()
    {
        var commit = CommitAndGoBack("Notes.txt");
        _repo.WriteFile("NOTES.txt", Mine);
        var isSameFile = File.Exists(FullPath("notes.TXT"));

        var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);

        Assert.Equal(isSameFile ? ["NOTES.txt"] : [], scan.Files);
    }

    [Fact]
    public async Task TrackedFileThatTheCommitRenamesOnlyInTheCase_IsNotNamed()
    {
        _repo.Run("mv", "kept.txt", "KEPT.txt");
        _repo.Run("commit", "--quiet", "-m", "Rename");

        Assert.Empty((await _operations.ScanAsync("HEAD^", TestContext.Current.CancellationToken)).Files);
    }

    [Theory]
    [InlineData("appeared")]
    [InlineData("gone")]
    [InlineData("became a folder")]
    public async Task OtherFilesThanTheQuestionShowed_ChangeNothing(string change)
    {
        var commit = CommitAndGoBack("new.txt", "other.txt");
        _repo.WriteFile("new.txt", Mine);
        var shown = (await _operations.ScanAsync(commit, TestContext.Current.CancellationToken)).Files;
        if (change == "appeared")
        {
            _repo.WriteFile("other.txt", Mine);
        }
        else
        {
            File.Delete(FullPath("new.txt"));
            if (change == "became a folder")
            {
                _repo.WriteFile("new.txt/a.txt", Mine);
            }
        }

        var head = Sha("HEAD");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, shown, TestContext.Current.CancellationToken));

        Assert.StartsWith("Nothing was reset. The untracked files that the reset would overwrite changed", error.Message);
        Assert.Equal(head, Sha("HEAD"));
        Assert.Empty(_bin.Files);
        Assert.Empty(await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LockedIndex_ChangesNothing()
    {
        var commit = CommitAndGoBack("new.txt");
        _repo.WriteFile("new.txt", Mine);
        _repo.WriteFile(".git/index.lock", string.Empty);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, ["new.txt"], TestContext.Current.CancellationToken));

        Assert.StartsWith("Nothing was reset. Another git process is running", error.Message);
        Assert.Empty(_bin.Files);
    }

    [Fact]
    public async Task BinThatFails_StopsBeforeTheResetAndSaysWhatIsInTheBin()
    {
        var commit = CommitAndGoBack("a.txt", "b.txt");
        _repo.WriteFile("a.txt", Mine);
        _repo.WriteFile("b.txt", Mine);
        var head = Sha("HEAD");
        _bin.BeforeDelete = path =>
        {
            if (path.EndsWith("b.txt", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The bin is full.");
            }
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, ["a.txt", "b.txt"], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"The reset did not finish. 1 of 2 untracked files are in the {PlatformShell.TrashName}. The bin is full.",
            error.Message);
        Assert.Equal(head, Sha("HEAD"));
        Assert.Equal(Mine, Read("b.txt"));
    }

    [Fact]
    public async Task FileThatIsStillOnDiskAfterTheBin_StopsTheReset()
    {
        var commit = CommitAndGoBack("a.txt", "b.txt");
        _repo.WriteFile("a.txt", Mine);
        // Another program saves a new file while the bin works.
        _bin.BeforeDelete = _ => _repo.WriteFile("b.txt", Mine);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, ["a.txt"], TestContext.Current.CancellationToken));

        Assert.EndsWith("b.txt is still on disk.", error.Message);
        Assert.Equal(Mine, Read("b.txt"));
    }

    [Fact]
    public async Task JunctionAboveAFileOfTheCommit_RefusesAndKeepsTheOutsideFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var outside = new TempRepo();
        outside.WriteFile("x.txt", Mine);
        var commit = CommitAndGoBack("link/x.txt");
        using (var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", FullPath("link"), outside.RepoPath])
        {
            RedirectStandardOutput = true,
        })!)
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        try
        {
            var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken));

            Assert.Equal("link is a junction to another folder. Move it, then try again.", scan.Refusal);
            Assert.Equal($"Nothing was reset. {scan.Refusal}", error.Message);
            Assert.Equal(Mine, File.ReadAllText(Path.Combine(outside.RepoPath, "x.txt")));
        }
        finally
        {
            Directory.Delete(FullPath("link"));
        }
    }

    [Theory]
    [InlineData("new.txt", "new.txt.")]
    [InlineData("new.txt", "new.txt ")]
    [InlineData("new/a.txt", "new./a.txt")]
    public async Task NameThatWindowsReadsAsAnotherFile_RefusesAndKeepsTheNeighbor(string neighbor, string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // git for Windows refuses such a name, but a commit from another system can have it.
        var blob = _repo.Run("rev-parse", "HEAD:kept.txt").StandardOutput.Trim();
        _repo.Run("-c", "core.protectNTFS=false", "update-index", "--add", "--cacheinfo", $"100644,{blob},{name}");
        _repo.Run("-c", "core.protectNTFS=false", "commit", "--quiet", "-m", "Target");
        var commit = Sha("HEAD");
        _repo.Run("reset", "--quiet", "--mixed", "HEAD^");
        var head = Sha("HEAD");
        _repo.WriteFile(neighbor, Mine);

        // Only this prefix keeps a dot or a space at the end of a name.
        var raw = @"\\?\" + DiscardOps.ToFullPath(_repo.RepoPath, name);
        var rawFolder = raw[..raw.LastIndexOf('\\')];
        Directory.CreateDirectory(rawFolder);
        File.WriteAllText(raw, "junk");
        try
        {
            var scan = await _operations.ScanAsync(commit, TestContext.Current.CancellationToken);
            var error = await Record.ExceptionAsync(() => _operations.ResetAsync(commit, scan.Files, TestContext.Current.CancellationToken));

            Assert.Empty(_bin.Files);
            Assert.Equal(Mine, Read(neighbor));
            Assert.Equal("junk", File.ReadAllText(raw));
            Assert.Equal(head, Sha("HEAD"));
            Assert.Contains($"'{name}'", scan.Refusal);
            Assert.Equal($"Nothing was reset. {scan.Refusal}", Assert.IsType<InvalidOperationException>(error).Message);
        }
        finally
        {
            File.Delete(raw);
            if (name.Contains('/'))
            {
                Directory.Delete(rawFolder);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditsInASubmodule_AreNamedOnlyWhenTheResetDiscardsThem(bool recurse)
    {
        AddSubmodule();
        _repo.Run("config", "submodule.recurse", recurse ? "true" : "false");
        _repo.WriteFile("sub/inner.txt", Mine);

        var lost = await _operations.ReadLostChangesAsync("HEAD", TestContext.Current.CancellationToken);
        await _operations.ResetAsync("HEAD", [], TestContext.Current.CancellationToken);

        Assert.Equal(recurse ? ["sub"] : [], lost.Select(change => change.Path));
        Assert.Equal(recurse ? "one\n" : Mine, Read("sub/inner.txt").ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task SubmoduleWhereTheCommitHasAFile_IsNamed()
    {
        _repo.WriteFile("sub", "old\n");
        _repo.Commit("File");
        var commit = Sha("HEAD");
        _repo.Run("rm", "--quiet", "sub");
        _repo.Run("commit", "--quiet", "-m", "Remove");
        AddSubmodule();
        _repo.WriteFile("sub/inner.txt", Mine);

        var lost = await _operations.ReadLostChangesAsync(commit, TestContext.Current.CancellationToken);

        Assert.Equal(["sub"], lost.Select(change => change.Path));
    }

    [Fact]
    public async Task FileInThePlaceOfASubmodule_IsNamed()
    {
        AddSubmodule();
        TestDirectory.Delete(FullPath("sub"));
        _repo.WriteFile("sub", Mine);

        var lost = await _operations.ReadLostChangesAsync("HEAD", TestContext.Current.CancellationToken);

        Assert.Equal(["sub"], lost.Select(change => change.Path));
    }

    private void AddSubmodule()
    {
        using var library = new TempRepo();
        library.WriteFile("inner.txt", "one\n");
        library.Commit("Library");
        _repo.Run("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", library.RepoPath, "sub");
        _repo.Run("commit", "--quiet", "-m", "Add submodule");
    }

    /// <summary>Adds the files in a new commit, then goes back to the commit before it.</summary>
    private string CommitAndGoBack(string path, string? second = null, string? remove = null)
    {
        if (remove is not null)
        {
            _repo.Run("rm", "--quiet", "-r", remove);
        }

        _repo.WriteFile(path, "target\n");
        if (second is not null)
        {
            _repo.WriteFile(second, "target\n");
        }

        _repo.Run("add", "--force", "--all", ".");
        _repo.Run("commit", "--quiet", "-m", "Target");
        var commit = Sha("HEAD");
        _repo.Run("reset", "--quiet", "--hard", "HEAD^");
        return commit;
    }

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();

    private string FullPath(string path) => Path.Combine(_repo.RepoPath, path);

    private string Read(string path) => File.ReadAllText(FullPath(path));
}
