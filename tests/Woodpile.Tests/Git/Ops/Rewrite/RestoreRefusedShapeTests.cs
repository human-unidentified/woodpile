using System.Diagnostics;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RestoreRefusedShapeTests
{
    // Each case: the backup tracks "path". The shape on disk is one that a stash cannot keep.
    [Theory]
    [InlineData("folder-at-file", true)]
    [InlineData("folder-at-file", false)]
    [InlineData("file-above", true)]
    [InlineData("file-above", false)]
    [InlineData("tracked-file-now-folder", true)]
    [InlineData("tracked-file-now-folder", false)]
    [InlineData("tracked-folder-now-file", true)]
    [InlineData("tracked-folder-now-file", false)]
    [InlineData("head-only-file-now-folder", true)]
    [InlineData("untracked-repository-at-file", true)]
    [InlineData("untracked-repository-at-file", false)]
    [InlineData("ignored-repository-above", true)]
    [InlineData("folder-became-submodule", true)]
    public async Task UndoBackupAsync_ShapeThatAStashCannotKeep_RefusesBeforeAnyChange(string shape, bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var (backup, kept, named) = CreateShape(repo, shape);
        repo.WriteFile("new.txt", "untracked\n");
        var before = Snapshot(repo);

        var scan = await operations.ScanRestoreAsync(repo.RepoPath, backup, stashLocalChanges, TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(scan.Refusal, exception.Message);
        Assert.Contains(named, exception.Message);
        Assert.EndsWith("Move it, then restore again.", exception.Message);
        Assert.Equal(before, Snapshot(repo));
        Assert.Equal("mine\n", Read(repo, kept));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_JunctionAboveThePath_RefusesAndKeepsTheOutsideFolder(bool ignored)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = new TempRepo();
        using var outside = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithoutLater(repo, "a/local/x.txt");
        outside.WriteFile("x.txt", "mine\n");
        repo.WriteFile("a/keep.txt", "keep\n");
        var junction = Path.Combine(repo.RepoPath, "a", "local");
        Directory.Delete(junction);
        using (var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", junction, outside.RepoPath])
        {
            RedirectStandardOutput = true,
        })!)
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        if (ignored)
        {
            Exclude(repo, "local");
        }

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("a/local is a junction", exception.Message);
            Assert.Equal("mine\n", Read(outside, "x.txt"));
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_SubmoduleInBackupIsNowAnIgnoredFile_IsStashed(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("update-index", "--add", "--cacheinfo", $"160000,{head},lib");
        repo.Run("commit", "--quiet", "-m", "Add lib");
        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("rm", "--cached", "--quiet", "lib");
        repo.Run("commit", "--quiet", "-m", "Remove lib");
        Exclude(repo, "lib");
        repo.WriteFile("lib", "mine\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("mine\n", repo.Run("show", "stash@{0}:lib").StandardOutput);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_OutsideTheSparseCheckout_Refuses(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = SharedStart.CopyTo(repo, $"{nameof(RestoreRefusedShapeTests)} sparse", start =>
        {
            start.WriteFile("in/a.txt", "a\n");
            start.WriteFile("out/b.txt", "b\n");
            return BackUpThenRemove(start, "out/local.cfg");
        });
        repo.Run("sparse-checkout", "set", "in");
        Exclude(repo, "*.cfg");
        repo.WriteFile("out/local.cfg", "mine\n");
        var before = Snapshot(repo);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith("out/local.cfg is outside the sparse checkout.", exception.Message);
        Assert.Equal(before, Snapshot(repo));
        Assert.Equal("mine\n", Read(repo, "out/local.cfg"));
    }

    [Fact]
    public async Task UndoBackupAsync_ManyFilesAndCleanTree_StashesAllOfThem()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var (backup, files) = await CreateManyIgnoredFilesAsync(repo, operations);

        await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("mine\n", repo.Run("show", $"stash@{{0}}:{files[^1]}").StandardOutput);
        Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_ManyFilesOtherChangesAndNoStash_RefusesBeforeAnyChange()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var (backup, files) = await CreateManyIgnoredFilesAsync(repo, operations);
        repo.WriteFile("new.txt", "untracked\n");
        var before = Snapshot(repo);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(RewriteOps.TooManyFilesMessage, exception.Message);
        Assert.Equal(before, Snapshot(repo));
        Assert.Equal("mine\n", Read(repo, files[^1]));
    }

    [Fact]
    public async Task UndoBackupAsync_StashFailsAfterAdd_KeepsTheStagedRemoval()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile(".env", "committed\n");
        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("rm", "--cached", "--quiet", ".env");
        Exclude(repo, ".env");
        repo.WriteFile(".env", "mine\n");
        // git can add to the index, but cannot write the stash.
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "refs", "stash.lock"), string.Empty);
        var before = repo.Run("ls-files", "--stage").StandardOutput;

        await Assert.ThrowsAsync<GitException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(before, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal("mine\n", Read(repo, ".env"));
    }

    [Fact]
    public async Task UndoBackupAsync_StagedChangeAndNoStash_SaysSoInTheStashName()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithoutLater(repo, "local.cfg");
        Exclude(repo, "*.cfg");
        repo.WriteFile("local.cfg", "mine\n");
        repo.WriteFile("staged.txt", "staged\n");
        repo.Run("add", "staged.txt");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.StartsWith("Woodpile: ignored files and staged changes before restoring ", stash);
    }

    [Fact]
    public async Task UndoBackupAsync_JunctionThatReplacedATrackedFolder_Refuses()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = new TempRepo();
        using var outside = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile("local/a.txt", "old\n");
        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("local/a.txt", "newer\n");
        repo.Commit("Second");
        var junction = Path.Combine(repo.RepoPath, "local");
        Directory.Delete(junction, recursive: true);
        outside.WriteFile("a.txt", "mine\n");
        using (var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", junction, outside.RepoPath])
        {
            RedirectStandardOutput = true,
        })!)
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken));

            Assert.StartsWith("local is a junction", exception.Message);
            Assert.Equal("mine\n", Read(outside, "a.txt"));
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    private static (string Backup, string Kept, string Named) CreateShape(TempRepo repo, string shape)
    {
        switch (shape)
        {
            case "folder-at-file":
            {
                var backup = CreateBackupWithoutLater(repo, "data");
                Exclude(repo, "*.log");
                repo.WriteFile("data/x.log", "mine\n");
                return (backup, "data/x.log", "data");
            }

            case "file-above":
            {
                var backup = CreateBackupWithoutLater(repo, "local/a");
                Directory.Delete(Path.Combine(repo.RepoPath, "local"));
                Exclude(repo, "local");
                repo.WriteFile("local", "mine\n");
                return (backup, "local", "local");
            }

            case "tracked-file-now-folder":
            case "tracked-folder-now-file":
            {
                var tracked = shape == "tracked-file-now-folder" ? "data" : "local/a";
                var backup = CreateBackupOfOneFile(repo, tracked, "old\n");
                if (tracked == "data")
                {
                    File.Delete(Path.Combine(repo.RepoPath, "data"));
                    Exclude(repo, "*.log");
                    repo.WriteFile("data/x.log", "mine\n");
                    return (backup, "data/x.log", "data");
                }

                Directory.Delete(Path.Combine(repo.RepoPath, "local"), recursive: true);
                Exclude(repo, "local");
                repo.WriteFile("local", "mine\n");
                return (backup, "local", "local");
            }

            case "head-only-file-now-folder":
            {
                var backup = CreateBackupOfOneFile(repo, "file.txt", "one\n");
                repo.WriteFile("data", "new\n");
                repo.Commit("Second");
                repo.Run("rm", "--quiet", "data");
                Exclude(repo, "*.log");
                repo.WriteFile("data/x.log", "mine\n");
                return (backup, "data/x.log", "data");
            }

            case "untracked-repository-at-file":
            {
                var backup = CreateBackupWithoutLater(repo, "v");
                repo.Run("init", "--quiet", "v");
                repo.WriteFile("v/a.txt", "mine\n");
                return (backup, "v/a.txt", "v is a git repository");
            }

            case "ignored-repository-above":
            {
                var backup = CreateBackupWithoutLater(repo, "v/a.txt");
                repo.Run("init", "--quiet", "v");
                repo.WriteFile("v/a.txt", "mine\n");
                Exclude(repo, "v/");
                return (backup, "v/a.txt", "v is a git repository");
            }

            default:
            {
                var backup = CreateBackupOfOneFile(repo, "lib/a.txt", "old\n");
                repo.Run("rm", "--quiet", "-r", "lib");
                var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
                repo.Run("init", "--quiet", "lib");
                repo.WriteFile("lib/a.txt", "mine\n");
                repo.Run("update-index", "--add", "--cacheinfo", $"160000,{head},lib");
                repo.Run("commit", "--quiet", "-m", "lib is a submodule");
                return (backup, "lib/a.txt", "lib is a git repository");
            }
        }
    }

    /// <summary>The backup tracks the file. The next commit removes it.</summary>
    private static string CreateBackupWithoutLater(TempRepo repo, string file)
    {
        var backup = SharedStart.CopyTo(
            repo, $"{nameof(RestoreRefusedShapeTests)} without {file}", start => BackUpThenRemove(start, file));
        // git removes the empty folder, and some cases need it again.
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo.RepoPath, file))!);
        return backup;
    }

    private static string BackUpThenRemove(TempRepo repo, string file)
    {
        repo.WriteFile(file, "old\n");
        var backup = CommitAndBackUp(repo, "First");
        repo.Run("rm", "--quiet", "--", file);
        repo.Run("commit", "--quiet", "-m", "Second");
        return backup;
    }

    private static string CommitAndBackUp(TempRepo repo, string message)
    {
        repo.Commit(message);
        return new RewriteOps(repo.Runner).CreateBackupAsync(repo.RepoPath).GetAwaiter().GetResult().RefName;
    }

    /// <summary>One commit that tracks the file, and a backup of it.</summary>
    private static string CreateBackupOfOneFile(TempRepo repo, string file, string content) =>
        SharedStart.CopyTo(repo, $"{nameof(RestoreRefusedShapeTests)} one {file} {content}", start =>
        {
            start.WriteFile(file, content);
            return CommitAndBackUp(start, "First");
        });

    private static async Task<(string Backup, string[] Files)> CreateManyIgnoredFilesAsync(TempRepo repo, RewriteOps operations)
    {
        var files = Enumerable.Range(0, 1200).Select(index => $"settings/local-{index:D4}.cfg").ToArray();
        foreach (var path in files)
        {
            repo.WriteFile(path, "old\n");
        }

        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        repo.Run("rm", "--quiet", "-r", "settings");
        repo.Run("commit", "--quiet", "-m", "Second");
        Exclude(repo, "*.cfg");
        foreach (var path in files)
        {
            repo.WriteFile(path, "mine\n");
        }

        return (backup.RefName, files);
    }

    private static void Exclude(TempRepo repo, string pattern) =>
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), pattern + "\n");

    private static string Read(TempRepo repo, string path) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, path));

    private static string Snapshot(TempRepo repo) => string.Join(
        "\n---\n",
        repo.Run("rev-parse", "HEAD").StandardOutput,
        repo.Run("ls-files", "--stage").StandardOutput,
        repo.Run("stash", "list").StandardOutput,
        repo.Run("for-each-ref", "refs/woodpile").StandardOutput);
}
