using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// A discard must never destroy what git does not have. Each test goes the way of the app: status, selection,
// the confirmed paths, the discard.
[Trait("Category", "Integration")]
public sealed class DiscardSafetyTests
{
    [Theory]
    [InlineData("d/a/b.txt")]
    [InlineData("d/a/")]
    public async Task Discard_NewFileWhereAFolderWas_NotSelected_RefusesAndChangesNothing(string selected)
    {
        using var repo = NewRepo("d/a/b.txt", "d/z");
        Directory.Delete(Full(repo, "d/a"), recursive: true);
        repo.WriteFile("d/a", "new work");
        repo.WriteFile("d/z", "changed");
        var shell = new Bin();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DiscardAsync(repo, shell, path => path.StartsWith(selected, StringComparison.Ordinal) || path == "d/z"));

        Assert.Contains("'d/a'", error.Message);
        Assert.Equal("new work", Read(repo, "d/a"));
        Assert.Equal("changed", Read(repo, "d/z"));
        Assert.Empty(shell.Deleted);
    }

    [Fact]
    public async Task Discard_NewFileWhereAFolderWas_Selected_MovesTheFileToTheBinBeforeTheRestore()
    {
        using var repo = NewRepo("d/a/b.txt", "d/z");
        Directory.Delete(Full(repo, "d/a"), recursive: true);
        repo.WriteFile("d/a", "new work");
        var shell = new Bin();

        await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["d/a=new work"], shell.Deleted);
        Assert.Equal("original", Read(repo, "d/a/b.txt"));
    }

    [Theory]
    [InlineData("d/a/b.txt", null)]
    [InlineData("d/a/deeper/skip.log", "*.log")]
    public async Task Discard_NewFolderWhereAFileWas_RefusesAndChangesNothing(string inTheWay, string? ignore)
    {
        using var repo = NewRepo("d/a", "d/z");
        if (ignore is not null)
        {
            repo.WriteFile(".gitignore", ignore);
            repo.Commit("ignore");
        }

        File.Delete(Full(repo, "d/a"));
        repo.WriteFile(inTheWay, "new work");
        repo.WriteFile("d/z", "changed");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DiscardAsync(repo, new Bin(), path => path is "d/a" or "d/z"));

        Assert.Contains("'d/a' is now a folder", error.Message);
        Assert.Contains($"'{inTheWay}'", error.Message);
        Assert.Equal("new work", Read(repo, inTheWay));
        Assert.Equal("changed", Read(repo, "d/z"));
    }

    [Fact]
    public async Task Discard_RepositoryWhereAFileWas_Refuses()
    {
        using var repo = NewRepo("d/a");
        File.Delete(Full(repo, "d/a"));
        CreateRepository(repo, "d/a");

        await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAsync(repo, new Bin(), path => path == "d/a"));

        Assert.Equal("nested work", Read(repo, "d/a/work.txt"));
    }

    [Fact]
    public async Task Discard_JunctionAboveATrackedFile_RefusesAndKeepsTheTarget()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo("d/a/b.txt");
        var target = Directory.CreateTempSubdirectory("woodpile-junction-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(target, "b.txt"), "outside work");
            Directory.Delete(Full(repo, "d/a"), recursive: true);
            using (var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Full(repo, "d\\a"), target])
            {
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            })!)
            {
                link.WaitForExit();
                Assert.Equal(0, link.ExitCode);
            }

            var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => new DiscardOps(session, new Bin()).DiscardAsync(["d/a/b.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken));
            // The list shows the file as deleted, but the link leads to a file with the same name.
            var ops = new DiscardOps(session, new Bin());
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ops.DiscardAsync(
                ["d/a/b.txt"], [], [], shown: ops.ReadStamps(["d/a/b.txt"], ["d/a/b.txt"]), cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("'d/a' is a link", error.Message);
            Assert.Equal("outside work", File.ReadAllText(Path.Combine(target, "b.txt")));
        }
        finally
        {
            Directory.Delete(Full(repo, "d/a"));
            Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public async Task Discard_WhenTheBinFails_DoesNotRestore()
    {
        using var repo = NewRepo("a.txt");
        repo.WriteFile("a.txt", "changed");
        repo.WriteFile("new.txt", "new work");

        await Assert.ThrowsAsync<DiscardException>(() => DiscardAsync(repo, new Bin { Fails = true }, _ => true));

        Assert.Equal("changed", Read(repo, "a.txt"));
    }

    [Fact]
    public async Task Discard_FolderWithANestedRepository_LeavesItAndNamesIt()
    {
        using var repo = NewRepo("src/a.cs");
        repo.WriteFile("src/a.cs", "changed");
        repo.WriteFile("src/new.cs", "new");
        CreateRepository(repo, "src/nested");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, path => path.StartsWith("src/", StringComparison.Ordinal), fromFolder: true);
        var question = DiscardQuestion.For(items, selection, "Recycle Bin")!;

        Assert.Equal(["src/new.cs=new"], shell.Deleted);
        Assert.Equal("nested work", Read(repo, "src/nested/work.txt"));
        Assert.Equal(["src/nested/"], selection.Repositories);
        Assert.Contains("Not touched: src/nested/ (a git repository).", question.Detail);
        Assert.Contains("1 untracked file is moved", question.Detail);
        Assert.Equal(["src/a.cs", "src/new.cs (untracked)"], question.Items);
    }

    [Fact]
    public async Task Discard_NewFolderAroundARepository_KeepsTheRepositoryComplete()
    {
        using var repo = NewRepo("a.txt");
        repo.WriteFile("outer/new.txt", "new");
        CreateRepository(repo, "outer/nested");

        await DiscardAsync(repo, new Bin(), _ => true);

        Assert.False(File.Exists(Full(repo, "outer/new.txt")));
        // Git needs these folders, also when they are empty.
        Assert.True(Directory.Exists(Full(repo, "outer/nested/.git/refs/tags")));
        Assert.True(Directory.Exists(Full(repo, "outer/nested/.git/objects/info")));
    }

    [Fact]
    public async Task Discard_OnlyANestedRepository_RemovesItAndCallsItARepository()
    {
        using var repo = NewRepo("src/a.cs");
        CreateRepository(repo, "src/nested");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, _ => true);
        var question = DiscardQuestion.For(items, selection, "Recycle Bin")!;

        Assert.False(Directory.Exists(Full(repo, "src/nested")));
        Assert.Equal("Delete the git repository 'src/nested/'?", question.Question);
    }

    [Fact]
    public async Task Discard_IntentToAddFile_MovesItToTheBinAndRemovesTheEntry()
    {
        using var repo = NewRepo("src/a.cs");
        repo.WriteFile("src/new.cs", "new work");
        repo.Run("add", "-N", "--", "src/new.cs");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["src/new.cs=new work"], shell.Deleted);
        Assert.False(File.Exists(Full(repo, "src/new.cs")));
        Assert.Empty(repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal("Delete file", DiscardQuestion.For(items, selection, "Recycle Bin")!.Title);
    }

    [Fact]
    public async Task Discard_MovedFileWithIntentToAdd_KeepsTheNewContentInTheBin()
    {
        using var repo = NewRepo("old.cs");
        File.Move(Full(repo, "old.cs"), Full(repo, "new.cs"));
        repo.Run("add", "-N", "--", "new.cs");
        var shell = new Bin();

        await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["new.cs=original"], shell.Deleted);
        Assert.False(File.Exists(Full(repo, "new.cs")));
    }

    [Fact]
    public async Task ReadFilesWithConflictMarkers_NamesOnlyTheFilesThatStillHaveThem()
    {
        using var repo = NewRepo("a.cs", "b.cs");
        repo.Branch("side");
        repo.WriteFile("a.cs", "mine");
        repo.WriteFile("b.cs", "mine");
        repo.Commit("mine");
        repo.Checkout("side");
        repo.WriteFile("a.cs", "theirs");
        repo.WriteFile("b.cs", "theirs");
        repo.Commit("theirs");
        await repo.Runner.RunAsync(repo.RepoPath, ["merge", "main"], new() { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("b.cs", "solved");

        var files = await new MergeOps(repo.Runner).ReadFilesWithConflictMarkersAsync(repo.RepoPath, ["a.cs", "b.cs"], TestContext.Current.CancellationToken);

        Assert.Equal(["a.cs"], files);
    }

    [Fact]
    public async Task DiscardAll_NewFiles_GoToTheBinWithTheirContentAndUntrackedFilesStay()
    {
        using var repo = NewRepo("moved.txt", "renamed.txt", "changed.txt");
        repo.WriteFile("added.txt", "staged");
        repo.Run("add", "added.txt");
        repo.WriteFile("added.txt", "edited after add");
        repo.WriteFile("sub/intent.txt", "intent");
        repo.Run("add", "-N", "sub/intent.txt");
        repo.Run("mv", "renamed.txt", "renamed2.txt");
        repo.WriteFile("renamed2.txt", "original and more");
        File.Move(Full(repo, "moved.txt"), Full(repo, "moved2.txt"));
        repo.Run("add", "-N", "moved2.txt");
        repo.WriteFile("changed.txt", "changed");
        repo.WriteFile("untracked.txt", "keep me");
        var shell = new Bin();

        var newFiles = await DiscardAllAsync(repo, shell);

        Assert.Equal(["added.txt", "moved2.txt", "renamed2.txt", "sub/intent.txt"], newFiles.Order(StringComparer.Ordinal));
        Assert.Equal(
            ["added.txt=edited after add", "moved2.txt=original", "renamed2.txt=original and more", "sub/intent.txt=intent"],
            shell.Deleted.Order(StringComparer.Ordinal));
        Assert.Equal("?? untracked.txt", Status(repo));
        Assert.Equal("original", Read(repo, "moved.txt"));
        Assert.Equal("original", Read(repo, "renamed.txt"));
        Assert.Equal("original", Read(repo, "changed.txt"));
        Assert.False(Directory.Exists(Full(repo, "sub")));
    }

    [Theory]
    [InlineData("d/a/untracked.txt")]
    [InlineData("d/a/deeper/skip.log")]
    public async Task DiscardAll_FolderWhereAFileWas_WithAFileThatGitDoesNotHave_RefusesAndChangesNothing(string inTheWay)
    {
        using var repo = NewRepo("d/a");
        repo.WriteFile(".git/info/exclude", "*.log");
        File.Delete(Full(repo, "d/a"));
        repo.WriteFile("d/a/staged.txt", "staged work");
        repo.Run("add", "-A", "d");
        repo.WriteFile(inTheWay, "only here");
        var before = Status(repo);
        var shell = new Bin();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAllAsync(repo, shell));

        Assert.Contains($"'{inTheWay}'", error.Message);
        Assert.Equal("only here", Read(repo, inTheWay));
        Assert.Equal("staged work", Read(repo, "d/a/staged.txt"));
        Assert.Equal(before, Status(repo));
        Assert.Empty(shell.Deleted);
    }

    [Fact]
    public async Task DiscardAll_UntrackedFileAtAStagedDeletion_RefusesAndKeepsIt()
    {
        using var repo = NewRepo("kept.txt");
        repo.Run("rm", "--quiet", "--cached", "kept.txt");
        repo.WriteFile("kept.txt", "only on disk");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAllAsync(repo, new Bin()));

        Assert.Contains("'kept.txt'", error.Message);
        Assert.Equal("only on disk", Read(repo, "kept.txt"));
    }

    [Fact]
    public async Task DiscardAll_WhenTheBinFails_DoesNotRestore()
    {
        using var repo = NewRepo("changed.txt");
        repo.WriteFile("changed.txt", "changed");
        repo.WriteFile("added.txt", "new");
        repo.Run("add", "added.txt");
        var before = Status(repo);

        await Assert.ThrowsAsync<DiscardException>(() => DiscardAllAsync(repo, new Bin { Fails = true }));

        Assert.Equal("changed", Read(repo, "changed.txt"));
        Assert.Equal(before, Status(repo));
    }

    [Fact]
    public async Task DiscardAll_ConflictThatGitRefuses_PutsNothingInTheBin()
    {
        using var repo = NewRepo("f.txt");
        repo.Run("checkout", "--quiet", "-b", "side");
        repo.WriteFile("f.txt", "side");
        repo.Commit("side");
        repo.Checkout("main");
        repo.Run("rm", "--quiet", "f.txt");
        repo.Commit("remove");
        await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new() { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("added.txt", "new");
        repo.Run("add", "added.txt");
        var shell = new Bin();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAllAsync(repo, shell));

        Assert.Contains("'f.txt'", error.Message);
        Assert.Empty(shell.Deleted);
        Assert.Equal("new", Read(repo, "added.txt"));
    }

    [Fact]
    public async Task DiscardAll_DuringAMerge_MovesTheNewFilesOfTheMergeToTheBin()
    {
        using var repo = NewRepo("c.txt");
        repo.Run("checkout", "--quiet", "-b", "side");
        repo.WriteFile("c.txt", "side");
        repo.WriteFile("sidenew.txt", "from the merge");
        repo.Commit("side");
        repo.Checkout("main");
        repo.WriteFile("c.txt", "main");
        repo.Commit("main");
        await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new() { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new Bin();

        await DiscardAllAsync(repo, shell);

        Assert.Equal(["sidenew.txt=from the merge"], shell.Deleted);
        Assert.Equal("main", Read(repo, "c.txt"));
        Assert.Equal(string.Empty, Status(repo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAll_WhenTheRestoreCannotWork_PutsNothingInTheBin(bool hasCommit)
    {
        using var repo = new TempRepo();
        if (hasCommit)
        {
            repo.WriteFile("base.txt", "base");
            repo.Commit("initial");
        }

        repo.WriteFile("added.txt", "new");
        repo.Run("add", "added.txt");
        repo.WriteFile("added.txt", "new and more");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new Bin();
        var ops = new DiscardOps(session, shell);
        var newFiles = await ops.ReadNewFilesAsync(["added.txt"], TestContext.Current.CancellationToken);
        if (hasCommit)
        {
            // Another git process holds the index.
            repo.WriteFile(".git/index.lock", string.Empty);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => ops.DiscardAllAsync(["added.txt"], newFiles, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(shell.Deleted);
        Assert.Equal("new and more", Read(repo, "added.txt"));
    }

    [Fact]
    public async Task DiscardAll_Submodules_DoesNotTouchTheirFolders()
    {
        using var library = NewRepo("lib.txt");
        using var repo = NewRepo("root.txt");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "old");
        repo.Commit("add old");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "added");
        repo.Run("rm", "--quiet", "--cached", "old");
        var shell = new Bin();

        await DiscardAllAsync(repo, shell);

        Assert.Empty(shell.Deleted);
        Assert.Equal("original", Read(repo, "old/lib.txt"));
        Assert.Equal("original", Read(repo, "added/lib.txt"));
        Assert.Equal("?? added/", Status(repo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAll_CaseOnlyRename_EndsWithTheHeadContentAndKeepsTheEditInTheBin(bool edited)
    {
        using var repo = NewRepo("a.txt");
        repo.Run("mv", "a.txt", "A.txt");
        if (edited)
        {
            repo.WriteFile("A.txt", "edited");
        }

        var shell = new Bin();

        await DiscardAllAsync(repo, shell);

        Assert.Equal([edited ? "A.txt=edited" : "A.txt=original"], shell.Deleted);
        Assert.Equal(["a.txt"], Directory.GetFiles(repo.RepoPath).Select(Path.GetFileName));
        Assert.Equal("original", Read(repo, "a.txt"));
        Assert.Equal(string.Empty, Status(repo));
    }

    [Fact]
    public async Task Discard_CaseOnlyRenameWithAnEdit_EndsWithTheStagedContent()
    {
        using var repo = NewRepo("a.txt");
        repo.Run("mv", "a.txt", "A.txt");
        repo.WriteFile("A.txt", "edited");

        await DiscardAsync(repo, new Bin(), _ => true);

        Assert.Equal("original", Read(repo, "A.txt"));
        Assert.Equal("R  a.txt -> A.txt", Status(repo));
    }

    [Fact]
    public async Task Unstage_CaseOnlyRename_KeepsTheEditOnDisk()
    {
        using var repo = NewRepo("a.txt");
        repo.Run("mv", "a.txt", "A.txt");
        repo.WriteFile("A.txt", "edited");
        repo.Run("add", "A.txt");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var items = (await session.ReadStatusAsync(cancellationToken: TestContext.Current.CancellationToken)).Changes
            .Select(change => new FileChangeItem(change.Path, change.OldPath, change.Status, change.IsStaged));

        await new IndexOps(repo.Runner).UnstageAsync(repo.RepoPath, DiscardTargets.ForUnstage(items), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("edited", Read(repo, "A.txt"));
        // On Linux the two names are two files.
        Assert.Equal(OperatingSystem.IsLinux() ? " D a.txt\n?? A.txt" : " M a.txt", Status(repo));
    }

    [Theory]
    [InlineData(4, 2, "4 changed files. Your edits in them will be reverted. Woodpile keeps a backup in Actions > Backups. 2 new files are moved to the Recycle Bin. Untracked files are kept.")]
    [InlineData(1, 0, "1 changed file. Your edits in it will be reverted. Woodpile keeps a backup in Actions > Backups. Untracked files are kept.")]
    [InlineData(0, 1, "1 new file is moved to the Recycle Bin. Untracked files are kept.")]
    public void DiscardAllQuestion_PutsTheLostEditsBeforeTheBin(int changed, int newFiles, string detail) =>
        Assert.Equal(detail, DiscardQuestion.AllDetail(changed, newFiles, "Recycle Bin"));

    [Fact]
    public void CountWithLostEdits_LeavesOutNewAndUntrackedFiles() =>
        Assert.Equal(1, DiscardTargets.CountWithLostEdits(
            [
                new("edited.txt", null, FileChangeStatus.Modified, IsStaged: true),
                new("edited.txt", null, FileChangeStatus.Modified, IsStaged: false),
                new("added.txt", null, FileChangeStatus.Added, IsStaged: true),
                new("untracked.txt", null, FileChangeStatus.Untracked, IsStaged: false),
            ],
            ["added.txt"]));

    [Fact]
    public void CountTouched_LooksOnDiskOnlyForFolderRows()
    {
        var looked = new List<string>();

        var count = DiscardTargets.CountTouched(
            [new("a.txt", null, FileChangeStatus.Untracked, false), new("folder/", null, FileChangeStatus.Untracked, false), new("b.txt", null, FileChangeStatus.Modified, false)],
            path =>
            {
                looked.Add(path);
                return true;
            });

        Assert.Equal(["folder/"], looked);
        Assert.Equal(2, count);
    }

    [Theory]
    [InlineData("100644", false)]
    [InlineData("100644", true)]
    [InlineData("120000", false)]
    [InlineData("120000", true)]
    public async Task Discard_JunctionWhereATrackedFileWas_RefusesAndKeepsTheTarget(string mode, bool all)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo("d/z");
        repo.WriteFile("d/a", "elsewhere");
        var blob = repo.Run("hash-object", "-w", "d/a").StandardOutput.Trim();
        repo.Run("update-index", "--add", "--cacheinfo", $"{mode},{blob},d/a");
        repo.Run("commit", "--quiet", "-m", "add d/a");
        File.Delete(Full(repo, "d/a"));
        var target = Directory.CreateTempSubdirectory("woodpile-junction-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(target, "keep.txt"), "outside work");
            CreateJunction(Full(repo, "d\\a"), target);

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                if (all)
                {
                    await DiscardAllAsync(repo, new Bin());
                }
                else
                {
                    await DiscardAsync(repo, new Bin(), path => path == "d/a");
                }
            });

            Assert.Equal("outside work", File.ReadAllText(Path.Combine(target, "keep.txt")));
        }
        finally
        {
            Directory.Delete(Full(repo, "d/a"));
            Directory.Delete(target, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discard_TrackedFolderSymlinkWithANewTarget_IsRestoredAndTheTargetStays(bool all)
    {
        using var repo = NewRepo("d/z");
        repo.Run("config", "core.symlinks", "true");
        var first = Directory.CreateTempSubdirectory("woodpile-link-").FullName;
        var second = Directory.CreateTempSubdirectory("woodpile-link-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(second, "keep.txt"), "outside work");
            try
            {
                Directory.CreateSymbolicLink(Full(repo, "d/a"), first);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // This machine cannot create symbolic links.
                return;
            }

            repo.Commit("add link");
            Directory.Delete(Full(repo, "d/a"));
            Directory.CreateSymbolicLink(Full(repo, "d/a"), second);

            if (all)
            {
                await DiscardAllAsync(repo, new Bin());
            }
            else
            {
                await DiscardAsync(repo, new Bin(), path => path == "d/a");
            }

            Assert.Equal(string.Empty, Status(repo));
            Assert.Equal("outside work", File.ReadAllText(Path.Combine(second, "keep.txt")));
        }
        finally
        {
            if (new DirectoryInfo(Full(repo, "d/a")).LinkTarget is not null)
            {
                Directory.Delete(Full(repo, "d/a"));
            }

            Directory.Delete(first, recursive: true);
            Directory.Delete(second, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discard_FolderSymlinkWhereATrackedFileWas_RestoresTheFileAndKeepsTheTarget(bool all)
    {
        using var repo = NewRepo("d/a");
        repo.Run("config", "core.symlinks", "true");
        var content = Read(repo, "d/a");
        var target = Directory.CreateTempSubdirectory("woodpile-link-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(target, "keep.txt"), "outside work");
            File.Delete(Full(repo, "d/a"));
            try
            {
                Directory.CreateSymbolicLink(Full(repo, "d/a"), target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // This machine cannot create symbolic links.
                return;
            }

            if (all)
            {
                await DiscardAllAsync(repo, new Bin());
            }
            else
            {
                await DiscardAsync(repo, new Bin(), path => path == "d/a");
            }

            Assert.Equal(string.Empty, Status(repo));
            Assert.Equal(content, Read(repo, "d/a"));
            Assert.Equal("outside work", File.ReadAllText(Path.Combine(target, "keep.txt")));
            var backup = repo.Run("for-each-ref", "--format=%(refname)", "refs/woodpile/").StandardOutput.Trim();
            Assert.StartsWith("120000", repo.Run("ls-tree", backup, "d/a").StandardOutput);
        }
        finally
        {
            if (new DirectoryInfo(Full(repo, "d/a")).LinkTarget is not null)
            {
                Directory.Delete(Full(repo, "d/a"));
            }

            Directory.Delete(target, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discard_WithSubmoduleRecurse_KeepsTheWorkInsideTheSubmodule(bool all)
    {
        using var library = NewRepo("lib.txt");
        using var repo = NewRepo("root.txt");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "lib");
        repo.Commit("add lib");
        repo.Run("config", "submodule.recurse", "true");
        repo.WriteFile("lib/lib.txt", "work in the submodule");

        if (all)
        {
            await DiscardAllAsync(repo, new Bin());
        }
        else
        {
            await DiscardAsync(repo, new Bin(), path => path == "lib");
        }

        Assert.Equal("work in the submodule", Read(repo, "lib/lib.txt"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Discard_FileThatChangedAfterTheQuestion_RefusesAndChangesNothing(bool all, bool deleted)
    {
        using var repo = NewRepo("a.txt", "b.txt");
        repo.WriteFile("b.txt", "changed");
        if (deleted)
        {
            File.Delete(Full(repo, "a.txt"));
        }
        else
        {
            repo.WriteFile("a.txt", "first edit");
        }

        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var items = (await session.ReadStatusAsync(cancellationToken: TestContext.Current.CancellationToken)).Changes
            .Select(change => new FileChangeItem(change.Path, change.OldPath, change.Status, change.IsStaged))
            .ToList();
        var ops = new DiscardOps(session, new Bin());
        var paths = DiscardTargets.ForAll(items);
        // A deleted file that is back before the question, too: the list is older than the disk.
        if (deleted)
        {
            repo.WriteFile("a.txt", "written again");
        }

        var shown = ops.ReadStamps(paths, DiscardTargets.ShownDeleted(items));
        if (!deleted)
        {
            repo.WriteFile("a.txt", "a second, longer edit");
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => all
            ? ops.DiscardAllAsync(paths, [], shown, cancellationToken: TestContext.Current.CancellationToken) : ops.DiscardAsync(paths, [], [], shown: shown, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("'a.txt'", error.Message);
        Assert.Equal(deleted ? "written again" : "a second, longer edit", Read(repo, "a.txt"));
        Assert.Equal("changed", Read(repo, "b.txt"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discard_NewFilesOutsideTheSparseCone_LeaveTheIndex(bool all)
    {
        using var repo = NewRepo("in/a.txt", "out/x.txt");
        repo.Run("sparse-checkout", "set", "--cone", "in");
        repo.WriteFile("out/added.txt", "added");
        repo.Run("add", "--sparse", "out/added.txt");
        repo.WriteFile("out/intent.txt", "intent");
        repo.Run("add", "--sparse", "-N", "out/intent.txt");
        var shell = new Bin();

        if (all)
        {
            await DiscardAllAsync(repo, shell);

            Assert.Equal(["out/added.txt=added", "out/intent.txt=intent"], shell.Deleted.Order(StringComparer.Ordinal));
            Assert.Equal(string.Empty, Status(repo));
        }
        else
        {
            await DiscardAsync(repo, shell, path => path == "out/intent.txt");

            Assert.Equal(["out/intent.txt=intent"], shell.Deleted);
            Assert.Equal("A  out/added.txt", Status(repo));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialDiscard_FileThatOnlyHasItsNameInTheIndex_Refuses(bool moved)
    {
        using var repo = NewRepo("old.txt");
        if (moved)
        {
            File.Move(Full(repo, "old.txt"), Full(repo, "new.txt"));
        }
        else
        {
            repo.WriteFile("new.txt", "one");
        }

        var content = Read(repo, "new.txt");
        repo.Run("add", "-N", "new.txt");
        var file = (await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, "new.txt", false, null, cancellationToken: TestContext.Current.CancellationToken))[0];
        var partial = new PartialChangeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => partial.DiscardAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(PartialChangeOps.NewFileDiscardReason, error.Message);
        Assert.Equal(content, Read(repo, "new.txt"));
        Assert.True(await partial.ApplyToIndexAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], unstage: false, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static void CreateJunction(string path, string target)
    {
        using var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", path, target])
        {
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
        link.WaitForExit();
        Assert.Equal(0, link.ExitCode);
    }

    private static async Task<IReadOnlyList<string>> DiscardAllAsync(TempRepo repo, Bin shell)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var paths = DiscardTargets.ForAll((await session.ReadStatusAsync()).Changes
            .Select(change => new FileChangeItem(change.Path, change.OldPath, change.Status, change.IsStaged)
            {
                MovedFrom = change.MovedFrom,
            }));
        var ops = new DiscardOps(session, shell);
        var newFiles = await ops.ReadNewFilesAsync(paths);
        await ops.DiscardAllAsync(paths, newFiles);
        return newFiles;
    }

    private static string Status(TempRepo repo) =>
        repo.Run("status", "--porcelain", "--untracked-files=all").StandardOutput.TrimEnd();

    private static TempRepo NewRepo(params string[] files) =>
        SharedStart.Create($"{nameof(DiscardSafetyTests)} {string.Join('|', files)}", repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            foreach (var file in files)
            {
                repo.WriteFile(file, "original");
            }

            repo.Commit("initial");
        });

    private static void CreateRepository(TempRepo repo, string path)
    {
        repo.WriteFile($"{path}/work.txt", "nested work");
        repo.Run("init", "--quiet", Full(repo, path));
        repo.Run("-C", Full(repo, path), "add", "-A");
        repo.Run("-C", Full(repo, path), "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "--quiet", "-m", "nested");
    }

    private static async Task<(IReadOnlyList<FileChangeItem> Items, DiscardSelection Selection)> DiscardAsync(
        TempRepo repo,
        Bin shell,
        Func<string, bool> selected,
        bool fromFolder = false)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var items = (await session.ReadStatusAsync()).Changes
            .Where(change => !change.IsStaged && selected(change.Path))
            .Select(change => new FileChangeItem(change.Path, change.OldPath, change.Status, IsStaged: false))
            .ToList();
        var selection = await DiscardTargets.ForSelectionAsync(items, folder => session.ReadUntrackedFilesAsync(folder), fromFolder);
        await new DiscardOps(session, shell).DiscardAsync(
            selection.Tracked, selection.UntrackedFiles, selection.UntrackedFolders, selection.IntentToAdd);
        return (items, selection);
    }

    private static string Full(TempRepo repo, string path) => Path.Combine(repo.RepoPath, path);

    private static string Read(TempRepo repo, string path) =>
        File.Exists(Full(repo, path)) ? File.ReadAllText(Full(repo, path)) : "(gone)";

    private sealed class Bin : IPlatformShell
    {
        public List<string> Deleted { get; } = [];

        public bool Fails { get; init; }

        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path)
        {
            if (Fails)
            {
                throw new IOException("The bin is full.");
            }

            var name = path.TrimEnd('/', '\\');
            if (File.Exists(name))
            {
                var root = name;
                while (!Directory.Exists(Path.Combine(root, ".git")))
                {
                    root = Path.GetDirectoryName(root)!;
                }

                Deleted.Add($"{Path.GetRelativePath(root, name).Replace('\\', '/')}={File.ReadAllText(name)}");
                File.Delete(name);
            }
            else if (Directory.Exists(name))
            {
                foreach (var file in Directory.EnumerateFiles(name, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Deleted.Add(Path.GetFileName(name) + "/");
                Directory.Delete(name, recursive: true);
            }
        }

        public void AllowSetForegroundWindow(int processId) { }
    }
}
