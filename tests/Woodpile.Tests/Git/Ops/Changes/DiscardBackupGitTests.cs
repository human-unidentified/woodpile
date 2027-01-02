using System.Diagnostics;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiscardBackupGitTests
{
    [Fact]
    public async Task Discard_TrackedFile_CreatesOneBackupWithOnlyItsContent()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.WriteFile("b.txt", "base b\n");
        repo.WriteFile("staged.txt", "base staged\n");
        repo.WriteFile(".gitignore", "ignored.log\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited a\n");
        repo.WriteFile("staged.txt", "staged change\n");
        repo.Run("add", "staged.txt");
        repo.WriteFile("untracked.txt", "untracked\n");
        repo.WriteFile("ignored.log", "ignored\n");
        var head = Head(repo);
        var indexBefore = repo.Run("ls-files", "--stage").StandardOutput;
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new RecordingShell();

        await new DiscardOps(session, shell).DiscardAsync(["a.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("base\n", Read(repo, "a.txt"));
        Assert.Equal(indexBefore, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal("staged change\n", Read(repo, "staged.txt"));
        Assert.Equal("staged change\n", ReadIndexBlob(repo, "staged.txt"));
        Assert.Equal("untracked\n", Read(repo, "untracked.txt"));
        Assert.Equal("ignored\n", Read(repo, "ignored.log"));
        Assert.Empty(shell.Deleted);
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(BackupKind.Discard, backup.Kind);
        Assert.StartsWith("refs/woodpile/backup/discard/", backup.RefName);
        Assert.Equal("main", backup.Branch);
        Assert.StartsWith("main: 1 file, ", backup.Subject);
        Assert.Contains("woodpile discard backup", backup.Subject);
        Assert.Equal(["a.txt"], TreePaths(repo, backup.RefName));
        Assert.Equal("edited a\n", repo.Run("show", $"{backup.RefName}:a.txt").StandardOutput);
        Assert.Equal(head, repo.Run("rev-parse", $"{backup.RefName}^").StandardOutput.Trim());
        Assert.Equal("Woodpile <woodpile@localhost>", repo.Run("log", "-1", "--format=%an <%ae>", backup.Sha).StandardOutput.Trim());
        Assert.Equal("Woodpile <woodpile@localhost>", repo.Run("log", "-1", "--format=%cn <%ce>", backup.Sha).StandardOutput.Trim());
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task Discard_SeveralTrackedFiles_BackupHasOnlyThem()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base a\n");
        repo.WriteFile("b.txt", "base b\n");
        repo.WriteFile("c.txt", "base c\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited a\n");
        repo.WriteFile("b.txt", "edited b\n");
        repo.WriteFile("c.txt", "edited c\n");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["a.txt", "b.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("base a\n", Read(repo, "a.txt"));
        Assert.Equal("base b\n", Read(repo, "b.txt"));
        Assert.Equal("edited c\n", Read(repo, "c.txt"));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(["a.txt", "b.txt"], TreePaths(repo, backup.RefName));
        Assert.Equal("edited a\n", repo.Run("show", $"{backup.RefName}:a.txt").StandardOutput);
        Assert.Equal("edited b\n", repo.Run("show", $"{backup.RefName}:b.txt").StandardOutput);
        Assert.Contains("2 files", backup.Subject);
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardAll_BackupHasOnlyTrackedEdits()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        repo.WriteFile("added.txt", "new tracked\n");
        repo.Run("add", "added.txt");
        repo.WriteFile("untracked.txt", "keep\n");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new RecordingShell();
        var ops = new DiscardOps(session, shell);
        var paths = new[] { "a.txt", "added.txt" };
        var newFiles = await ops.ReadNewFilesAsync(paths, TestContext.Current.CancellationToken);

        await ops.DiscardAllAsync(paths, newFiles, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["added.txt=new tracked\n"], shell.Deleted);
        Assert.Equal("base\n", Read(repo, "a.txt"));
        Assert.Equal("keep\n", Read(repo, "untracked.txt"));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(BackupKind.Discard, backup.Kind);
        Assert.Equal(["a.txt"], TreePaths(repo, backup.RefName));
        Assert.Equal("edited\n", repo.Run("show", $"{backup.RefName}:a.txt").StandardOutput);
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task Discard_WithoutTrackedContentOnDisk_CreatesNoBackup()
    {
        using var repo = NewRepo();
        repo.WriteFile("deleted.txt", "base\n");
        repo.Commit("base");
        File.Delete(Path.Combine(repo.RepoPath, "deleted.txt"));
        repo.WriteFile("new.txt", "new\n");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new RecordingShell();
        var ops = new DiscardOps(session, shell);

        await ops.DiscardAsync([], ["new.txt"], [], cancellationToken: TestContext.Current.CancellationToken);
        await ops.DiscardAsync(["deleted.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.Equal("base\n", Read(repo, "deleted.txt"));
        Assert.Equal(["new.txt=new\n"], shell.Deleted);
        AssertNoTempIndex(repo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackupFailure_StopsDiscardBeforeAnyChange(bool all)
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        repo.WriteFile("new.txt", "new\n");
        repo.WriteFile("staged-new.txt", "added\n");
        repo.Run("add", "staged-new.txt");
        var before = repo.Run("status", "--porcelain").StandardOutput;
        var indexBefore = repo.Run("ls-files", "--stage").StandardOutput;
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var shell = new RecordingShell();
        var backups = new RewriteOps(repo.Runner)
        {
            BeforeCreateDiscardBackupForTests = () => throw new IOException("Backup failed."),
        };
        var ops = new DiscardOps(session, shell, backups);

        var error = await Assert.ThrowsAsync<DiscardException>(() => all
            ? ops.DiscardAllAsync(["a.txt", "new.txt", "staged-new.txt"], ["new.txt", "staged-new.txt"], cancellationToken: TestContext.Current.CancellationToken) : ops.DiscardAsync(["a.txt"], ["new.txt"], [], ["staged-new.txt"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith("Nothing was discarded. The edits could not be backed up first.\nBackup failed.", error.Message);
        Assert.Equal("edited\n", Read(repo, "a.txt"));
        Assert.Equal("new\n", Read(repo, "new.txt"));
        Assert.Equal("added\n", Read(repo, "staged-new.txt"));
        Assert.Empty(shell.Deleted);
        Assert.Equal(before, repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal(indexBefore, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Empty(await backups.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task Discard_KeepsExecutableModeInBackup()
    {
        using var repo = NewRepo();
        repo.WriteFile("script.sh", "echo base\n");
        repo.Run("add", "script.sh");
        repo.Commit("base");
        repo.Run("update-index", "--chmod=+x", "script.sh");
        repo.Run("commit", "--quiet", "-m", "executable");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                Path.Combine(repo.RepoPath, "script.sh"),
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        repo.WriteFile("script.sh", "echo edited\n");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["script.sh"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.StartsWith("100755 ", repo.Run("ls-tree", backup.RefName, "--", "script.sh").StandardOutput);
        Assert.Equal("echo edited\n", repo.Run("show", $"{backup.RefName}:script.sh").StandardOutput);
        Assert.Equal("echo base\n", Read(repo, "script.sh"));

        await new RewriteOps(repo.Runner).RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);

        Assert.Equal("echo edited\n", Read(repo, "script.sh"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(Path.Combine(repo.RepoPath, "script.sh")).HasFlag(UnixFileMode.UserExecute));
        }
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task Discard_KeepsSymlinkInBackup()
    {
        using var repo = NewRepo();
        repo.Run("config", "core.symlinks", "true");
        repo.WriteFile("old.txt", "old\n");
        repo.WriteFile("new.txt", "new\n");
        repo.Commit("files");
        var link = Path.Combine(repo.RepoPath, "link");
        File.CreateSymbolicLink(link, "old.txt");
        repo.Run("add", "link");
        repo.Commit("link");
        File.Delete(link);
        File.CreateSymbolicLink(link, "new.txt");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["link"], [], []);

        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath));
        Assert.StartsWith("120000 ", repo.Run("ls-tree", backup.RefName, "--", "link").StandardOutput);
        Assert.Equal("new.txt", repo.Run("show", $"{backup.RefName}:link").StandardOutput);
        Assert.Equal("old.txt", new FileInfo(link).LinkTarget);

        File.Delete(link);
        File.CreateSymbolicLink(link, "old.txt");
        var operations = new RewriteOps(repo.Runner);
        Assert.Equal(1, await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName));
        Assert.Equal("new.txt", new FileInfo(link).LinkTarget);
        Assert.Equal("old\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old.txt")));
        Assert.Equal(2, (await operations.ListBackupsAsync(repo.RepoPath)).Count);
    }

    [Fact]
    public async Task CreateDiscardBackup_WhenAnotherProcessTakesTheName_RetriesWithoutOverwriting()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        string? competingRef = null;
        operations.BeforeCreateRefBackupForTests = refName =>
        {
            if (competingRef is not null)
            {
                return;
            }

            competingRef = refName;
            repo.Run("update-ref", refName, "HEAD");
        };

        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(backup);
        Assert.NotNull(competingRef);
        Assert.NotEqual(competingRef, backup.RefName);
        Assert.Equal(Head(repo), Sha(repo, competingRef));
        Assert.Equal("edited\n", repo.Run("show", $"{backup.RefName}:a.txt").StandardOutput);
    }

    [Fact]
    public async Task RestoreDiscardBackup_RestoresOnlyBackupPathsAndKeepsIndex()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.WriteFile("b.txt", "base b\n");
        repo.WriteFile(".gitignore", "ignored.log\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        repo.WriteFile("a.txt", "newer\n");
        repo.WriteFile("b.txt", "staged b\n");
        repo.Run("add", "b.txt");
        repo.WriteFile("untracked.txt", "keep\n");
        repo.WriteFile("ignored.log", "ignored\n");
        var head = Head(repo);
        var indexBefore = repo.Run("ls-files", "--stage").StandardOutput;

        var count = await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);

        Assert.Equal(1, count);
        Assert.Equal("edited\n", Read(repo, "a.txt"));
        Assert.Equal("staged b\n", Read(repo, "b.txt"));
        Assert.Equal("staged b\n", ReadIndexBlob(repo, "b.txt"));
        Assert.Equal(indexBefore, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal(head, Head(repo));
        Assert.Equal("keep\n", Read(repo, "untracked.txt"));
        Assert.Equal("ignored\n", Read(repo, "ignored.log"));
        var backups = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal(2, backups.Count);
        Assert.All(backups, item => Assert.Equal(BackupKind.Discard, item.Kind));
        Assert.Contains(backups, item => item.RefName == backup.RefName);
        var safety = Assert.Single(backups, item => item.RefName != backup.RefName);
        Assert.Equal(["a.txt"], TreePaths(repo, safety.RefName));
        Assert.Equal("newer\n", repo.Run("show", $"{safety.RefName}:a.txt").StandardOutput);
        Assert.Equal(head, Sha(repo, $"{safety.RefName}^"));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_RestoringSafetyBackupReturnsPreviousState()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "first\n");
        var operations = new RewriteOps(repo.Runner);
        var first = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(first);
        repo.WriteFile("a.txt", "second\n");

        await operations.RestoreDiscardBackupAsync(repo.RepoPath, first.RefName, TestContext.Current.CancellationToken);

        Assert.Equal("first\n", Read(repo, "a.txt"));
        var safety = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken), item => item.RefName != first.RefName);
        Assert.Equal("second\n", repo.Run("show", $"{safety.RefName}:a.txt").StandardOutput);

        await operations.RestoreDiscardBackupAsync(repo.RepoPath, safety.RefName, TestContext.Current.CancellationToken);

        Assert.Equal("second\n", Read(repo, "a.txt"));
        var backups = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal(3, backups.Count);
        Assert.All(backups, item => Assert.Equal(BackupKind.Discard, item.Kind));
        var latest = Assert.Single(backups, item => item.RefName != first.RefName && item.RefName != safety.RefName);
        Assert.Equal("first\n", repo.Run("show", $"{latest.RefName}:a.txt").StandardOutput);
    }

    [Fact]
    public async Task RestoreDiscardBackup_WithAFolderInTheWay_RefusesBeforeWriting()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        File.Delete(Path.Combine(repo.RepoPath, "a.txt"));
        repo.WriteFile("a.txt/inner.txt", "folder work\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("'a.txt'", error.Message);
        Assert.Equal("folder work\n", Read(repo, "a.txt/inner.txt"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_WithAFileInTheParentFolder_RefusesBeforeWriting()
    {
        using var repo = NewRepo();
        repo.WriteFile("d/a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("d/a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["d/a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        Directory.Delete(Path.Combine(repo.RepoPath, "d"), recursive: true);
        repo.WriteFile("d", "file in the way\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("'d'", error.Message);
        Assert.Equal("file in the way\n", Read(repo, "d"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task RestoreDiscardBackup_WithAFolderLinkInTheWay_RefusesBeforeWriting()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"]);
        Assert.NotNull(backup);
        var target = Directory.CreateTempSubdirectory("woodpile-restore-link-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(target, "keep.txt"), "outside\n");
            File.Delete(Path.Combine(repo.RepoPath, "a.txt"));
            Directory.CreateSymbolicLink(Path.Combine(repo.RepoPath, "a.txt"), target);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName));

            Assert.Contains("'a.txt'", error.Message);
            Assert.Equal("outside\n", File.ReadAllText(Path.Combine(target, "keep.txt")));
            Assert.Equal(target, new DirectoryInfo(Path.Combine(repo.RepoPath, "a.txt")).LinkTarget);
            Assert.Single(await operations.ListBackupsAsync(repo.RepoPath));
        }
        finally
        {
            var link = Path.Combine(repo.RepoPath, "a.txt");
            if (new DirectoryInfo(link).LinkTarget is not null)
            {
                Directory.Delete(link);
            }

            Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public async Task RestoreDiscardBackup_WhenTheFileIsGone_RecreatesItWithoutSafetyBackup()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        File.Delete(Path.Combine(repo.RepoPath, "a.txt"));

        var count = await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);

        Assert.Equal(1, count);
        Assert.Equal("edited\n", Read(repo, "a.txt"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardAndRestore_MixedLineEndingsWithAutoCrlf_KeepRawBytes()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "true");
        repo.WriteFile("mixed.txt", "base\r\n");
        repo.Commit("base");
        var path = Path.Combine(repo.RepoPath, "mixed.txt");
        var working = "one\r\ntwo\nthree\r\n\r\n"u8.ToArray();
        File.WriteAllBytes(path, working);
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var operations = new RewriteOps(repo.Runner);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["mixed.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(working, await ReadObjectBytesAsync(repo, $"{backup.RefName}:mixed.txt"));
        var other = "other\r\nbytes\n"u8.ToArray();
        File.WriteAllBytes(path, other);

        Assert.Equal(1, await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));
        Assert.Equal(working, File.ReadAllBytes(path));
        var safety = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken), item => item.RefName != backup.RefName);
        Assert.Equal(other, await ReadObjectBytesAsync(repo, $"{safety.RefName}:mixed.txt"));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardAndRestore_LossyCleanFilter_KeepRawBytes()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "true");
        var stripspace = $"\"{repo.Runner.ExecutablePath.Replace('\\', '/')}\" stripspace";
        repo.Run("config", "filter.lossy.clean", stripspace);
        repo.Run("config", "filter.lossy.smudge", stripspace);
        repo.Run("config", "filter.lossy.required", "true");
        repo.WriteFile(".gitattributes", "filtered.txt filter=lossy\n");
        repo.WriteFile("filtered.txt", "base\n");
        repo.Commit("base");
        var path = Path.Combine(repo.RepoPath, "filtered.txt");
        var working = Encoding.UTF8.GetBytes("  keep spaces  \r\n\nlast line\t\r\n\r\n");
        File.WriteAllBytes(path, working);
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var operations = new RewriteOps(repo.Runner);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["filtered.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(working, await ReadObjectBytesAsync(repo, $"{backup.RefName}:filtered.txt"));
        var other = Encoding.UTF8.GetBytes("  other  \r\n\r\n");
        File.WriteAllBytes(path, other);

        Assert.Equal(1, await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));
        Assert.Equal(working, File.ReadAllBytes(path));
        var safety = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken), item => item.RefName != backup.RefName);
        Assert.Equal(other, await ReadObjectBytesAsync(repo, $"{safety.RefName}:filtered.txt"));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_DoesNotOverwriteHardLinkAlias()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var outside = Directory.CreateTempSubdirectory("woodpile-hardlink-").FullName;
        try
        {
            var alias = Path.Combine(outside, "alias.txt");
            File.WriteAllText(alias, "alias old\n");
            var path = Path.Combine(repo.RepoPath, "a.txt");
            File.Delete(path);
            CreateHardLink(path, alias);

            var count = await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);

            Assert.Equal(1, count);
            Assert.Equal("edited\n", Read(repo, "a.txt"));
            Assert.Equal("alias old\n", File.ReadAllText(alias));
            var safety = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken), item => item.RefName != backup.RefName);
            Assert.Equal("alias old\n", repo.Run("show", $"{safety.RefName}:a.txt").StandardOutput);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void CaseProbe_UsesRepositoryRootSpellingAndFallsBackSafely()
    {
        var root = Path.Combine(Path.GetTempPath(), "case-sensitive-ancestor", "volume", "repo");
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var queried = new List<string>();

        var insensitive = RewriteOps.IsCaseInsensitiveFileSystem(root, path =>
        {
            queried.Add(path);
            var parent = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(path) ?? string.Empty);
            return string.Equals(parent, fullRoot, StringComparison.Ordinal)
                && Path.GetFileName(path) is ".git" or ".GIT";
        });

        Assert.True(insensitive);
        Assert.NotEmpty(queried);
        Assert.All(
            queried,
            path => Assert.Equal(fullRoot, Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(path) ?? string.Empty)));
        Assert.Contains(queried, path => Path.GetFileName(path) == ".GIT");
        Assert.False(RewriteOps.IsCaseInsensitiveFileSystem(root, path => Path.GetFileName(path) == ".git"));
        Assert.True(RewriteOps.IsCaseInsensitiveFileSystem(root, path => Path.GetFileName(path) == ".git" ? true : null));
    }

    [Fact]
    public async Task RestoreDiscardBackup_UnderGitlinkWithDifferentCase_RefusesBeforeWriting()
    {
        using var repo = NewRepo();
        var probe = Path.Combine(repo.RepoPath, "CaseProbe.txt");
        File.WriteAllText(probe, string.Empty);
        var caseInsensitive = File.Exists(Path.Combine(repo.RepoPath, "CASEPROBE.TXT"));
        File.Delete(probe);
        if (!caseInsensitive)
        {
            return;
        }

        using var library = NewRepo();
        library.WriteFile("lib.txt", "lib\n");
        library.Commit("library");
        var libraryHead = Head(library);
        repo.WriteFile("Vendor/Lib/a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("Vendor/Lib/a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["Vendor/Lib/a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        Directory.Delete(Path.Combine(repo.RepoPath, "Vendor"), recursive: true);
        repo.Run("rm", "--quiet", "--cached", "-r", "-f", "Vendor");
        repo.Run("update-index", "--add", "--cacheinfo", $"160000,{libraryHead},vendor/lib");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("'vendor/lib'", error.Message);
        Assert.Contains("submodule", error.Message);
        Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, "Vendor")));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_UnderMissingAncestorGitlink_RefusesBeforeWriting()
    {
        using var library = NewRepo();
        library.WriteFile("lib.txt", "lib\n");
        library.Commit("library");
        var libraryHead = Head(library);
        using var repo = NewRepo();
        repo.WriteFile("vendor/lib/a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("vendor/lib/a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["vendor/lib/a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        Directory.Delete(Path.Combine(repo.RepoPath, "vendor"), recursive: true);
        repo.Run("rm", "--quiet", "--cached", "-r", "-f", "vendor");
        repo.Run("update-index", "--add", "--cacheinfo", $"160000,{libraryHead},vendor/lib");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("'vendor/lib'", error.Message);
        Assert.Contains("submodule", error.Message);
        Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, "vendor")));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardAndRestore_BinaryAndEmptyFiles_KeepExactBytes()
    {
        using var repo = NewRepo();
        repo.WriteFile("bin.dat", "base\n");
        repo.WriteFile("empty.txt", "base\n");
        repo.Commit("base");
        var binary = new byte[] { 0, 1, 2, 0, 13, 10, 255, 254, 0 };
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bin.dat"), binary);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "empty.txt"), []);
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var operations = new RewriteOps(repo.Runner);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync(["bin.dat", "empty.txt"], [], [], cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(binary, await ReadObjectBytesAsync(repo, $"{backup.RefName}:bin.dat"));
        Assert.Empty(await ReadObjectBytesAsync(repo, $"{backup.RefName}:empty.txt"));
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bin.dat"), [9, 0, 8]);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "empty.txt"), [1]);

        Assert.Equal(2, await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));
        Assert.Equal(binary, File.ReadAllBytes(Path.Combine(repo.RepoPath, "bin.dat")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(repo.RepoPath, "empty.txt")));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task CreateDiscardBackup_ManyFiles_CoversEveryFile()
    {
        using var repo = NewRepo();
        var paths = Enumerable.Range(0, 205).Select(number => $"many/f{number:D3}.txt").ToList();
        foreach (var path in paths)
        {
            repo.WriteFile(path, "base");
        }

        repo.Commit("base");
        foreach (var path in paths)
        {
            repo.WriteFile(path, $"edited {Path.GetFileNameWithoutExtension(path)}");
        }

        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, paths, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(backup);
        var listed = TreePaths(repo, backup.RefName);
        Assert.Equal(paths.Order(StringComparer.Ordinal), listed);
        Assert.Equal(
            "edited f204",
            Encoding.UTF8.GetString(await ReadObjectBytesAsync(repo, $"{backup.RefName}:many/f204.txt")));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardAndRestore_NewlineInFileName_KeepsFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        const string name = "line\nbreak.txt";
        repo.WriteFile(name, "base\n");
        repo.Commit("base");
        repo.WriteFile(name, "edited\n");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var operations = new RewriteOps(repo.Runner);

        await new DiscardOps(session, new RecordingShell()).DiscardAsync([name], [], [], cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal([name], TreePaths(repo, backup.RefName));
        repo.WriteFile(name, "other\n");

        Assert.Equal(1, await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));
        Assert.Equal("edited\n", Read(repo, name));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_ExistingUnixPermissions_ArePreserved()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.WriteFile("script.sh", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        repo.WriteFile("script.sh", "edited\n");
        File.SetUnixFileMode(
            Path.Combine(repo.RepoPath, "script.sh"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt", "script.sh"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        var script = Path.Combine(repo.RepoPath, "script.sh");
        File.WriteAllText(plain, "current\n");
        File.WriteAllText(script, "current\n");
        File.SetUnixFileMode(plain, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);

        Assert.Equal("edited\n", File.ReadAllText(plain));
        Assert.Equal("edited\n", File.ReadAllText(script));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(plain));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(script));
    }

    [Fact]
    public async Task RestoreDiscardBackup_UnderASubmodule_RefusesBeforeWriting()
    {
        using var library = NewRepo();
        library.WriteFile("lib.txt", "lib\n");
        library.Commit("library");
        using var repo = NewRepo();
        repo.WriteFile("lib/a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("lib/a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["lib/a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        repo.Run("rm", "--quiet", "-r", "-f", "lib");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "lib");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("'lib'", error.Message);
        Assert.Contains("submodule", error.Message);
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "lib", "a.txt")));
        Assert.Equal("lib\n", File.ReadAllText(Path.Combine(repo.RepoPath, "lib", "lib.txt")).ReplaceLineEndings("\n"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DeleteBackup_WithExpectedSha_KeepsARefThatMoved()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "first\n");
        var operations = new RewriteOps(repo.Runner);
        var first = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(first);
        repo.WriteFile("a.txt", "second\n");
        var second = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(second);
        Assert.NotEqual(first.Sha, second.Sha);
        repo.Run("update-ref", first.RefName, second.Sha);

        await Assert.ThrowsAsync<GitException>(() => operations.DeleteBackupAsync(repo.RepoPath, first.RefName, first.Sha, TestContext.Current.CancellationToken));

        Assert.Equal(second.Sha, Sha(repo, first.RefName));
        await operations.DeleteBackupAsync(repo.RepoPath, first.RefName, second.Sha, TestContext.Current.CancellationToken);
        var remaining = await repo.Runner.RunAsync(repo.RepoPath, ["show-ref", "--verify", "--quiet", first.RefName], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, remaining.ExitCode);
    }

    [Fact]
    public async Task RestoreDiscardBackup_DuringAMerge_RefusesBeforeWriting()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.WriteFile("c.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        repo.Run("switch", "--quiet", "-c", "side");
        repo.WriteFile("c.txt", "side\n");
        repo.Commit("side");
        repo.Checkout("main");
        repo.WriteFile("c.txt", "main\n");
        repo.Commit("main");
        await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new() { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Equal(RewriteOps.UnfinishedOperationMessage, error.Message);
        Assert.Equal("edited\n", Read(repo, "a.txt"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task RestoreDiscardBackup_WrongOrMissingRef_Refuses()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var headBackup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var discard = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(discard);

        var wrongKind = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, headBackup.RefName, TestContext.Current.CancellationToken));
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, "refs/woodpile/backup/discard/20990101-000000", TestContext.Current.CancellationToken));
        var foreign = await Assert.ThrowsAsync<ArgumentException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, "refs/heads/main", TestContext.Current.CancellationToken));
        var asRef = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreRefBackupAsync(repo.RepoPath, discard.RefName, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("not a backup of discarded edits", wrongKind.Message);
        Assert.Contains("not found", missing.Message);
        Assert.Contains("refs/woodpile/backup/", foreign.Message);
        Assert.Contains("not a deleted branch or a dropped stash", asRef.Message);
        Assert.Equal("edited\n", Read(repo, "a.txt"));
        Assert.Equal(2, (await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Count);
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreDiscardBackup_WhenSafetyBackupFails_RestoresNothing()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        repo.WriteFile("a.txt", "newer\n");
        operations.BeforeCreateDiscardBackupForTests = () => throw new InvalidOperationException("No backup.");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.StartsWith("Nothing was restored.", error.Message);
        Assert.Contains("No backup.", error.Message);
        Assert.Equal("newer\n", Read(repo, "a.txt"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [NeedsFact(MachineAbility.LockFile)]
    public async Task RestoreDiscardBackup_WhenAFileIsLocked_NamesTheSafetyBackup()
    {
        using var repo = NewRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["a.txt"]);
        Assert.NotNull(backup);
        repo.WriteFile("a.txt", "newer\n");
        string error;
        using (new FileStream(Path.Combine(repo.RepoPath, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            error = (await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName))).Message;
        }

        Assert.Contains("The restore is not complete.", error);
        Assert.Contains("backup refs/woodpile/backup/discard/", error);
        Assert.Equal("newer\n", Read(repo, "a.txt"));
        var backups = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.Equal(2, backups.Count);
        var safety = Assert.Single(backups, item => item.RefName != backup.RefName);
        Assert.Equal("newer\n", repo.Run("show", $"{safety.RefName}:a.txt").StandardOutput);
        AssertNoTempIndex(repo);
    }

    private static TempRepo NewRepo()
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        return repo;
    }

    private static string Read(TempRepo repo, string path) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, path.Replace('/', Path.DirectorySeparatorChar)));

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static string Sha(TempRepo repo, string revision) => repo.Run("rev-parse", revision).StandardOutput.Trim();

    private static string ReadIndexBlob(TempRepo repo, string path) =>
        repo.Run("show", $":{path}").StandardOutput;

    private static async Task<byte[]> ReadObjectBytesAsync(TempRepo repo, string revision)
    {
        using var stream = new MemoryStream();
        await repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "blob", revision], stream);
        return stream.ToArray();
    }

    private static IReadOnlyList<string> TreePaths(TempRepo repo, string revision)
    {
        var output = repo.Run("ls-tree", "-r", "-z", "--name-only", revision).StandardOutput;
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static void AssertNoTempIndex(TempRepo repo)
    {
        var gitDir = Path.Combine(repo.RepoPath, ".git");
        Assert.Empty(Directory.EnumerateFileSystemEntries(gitDir, "woodpile-backup-*"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo.RepoPath, ".woodpile-restore-*", SearchOption.AllDirectories));
    }

    private static void CreateHardLink(string link, string target)
    {
        using var process = OperatingSystem.IsWindows()
            ? Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/H", link, target])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!
            : Process.Start(new ProcessStartInfo("ln", [target, link])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"Could not create a hard link: {process.StandardError.ReadToEnd()}");
    }

    private sealed class RecordingShell : IPlatformShell
    {
        public List<string> Deleted { get; } = [];

        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path)
        {
            if (File.Exists(path))
            {
                Deleted.Add($"{Path.GetFileName(path)}={File.ReadAllText(path)}");
                File.Delete(path);
            }
            else if (Directory.Exists(path))
            {
                Deleted.Add($"{Path.GetFileName(path)}/");
                Directory.Delete(path, recursive: true);
            }
        }

        public void AllowSetForegroundWindow(int processId) { }
    }
}
