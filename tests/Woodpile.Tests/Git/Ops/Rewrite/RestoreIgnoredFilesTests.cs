using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RestoreIgnoredFilesTests
{
    private const string OddName = "my [1] \u00e9\u0436.cfg";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_IgnoredFileInBackup_IsStashedAndOtherIgnoredFilesStay(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithFilesThatAreIgnoredLater(repo, ".env", OddName);
        repo.WriteFile(".env", "my secret\n");
        repo.WriteFile(OddName, "my config\n");
        repo.WriteFile("bin/out.txt", "build output\n");
        string? reported = null;

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, name => reported = name, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("old .env\n", Read(repo, ".env"));
        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
        Assert.Equal("my config\n", ReadStashed(repo, OddName));
        Assert.Equal("build output\n", Read(repo, "bin/out.txt"));
        Assert.NotNull(stash);
        Assert.Equal(stash, reported);
        var entry = Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Contains(stash, entry.Message);
        Assert.DoesNotContain("bin/out.txt", StashedPaths(repo));
    }

    [Fact]
    public async Task UndoBackupAsync_WithoutStash_StashesOnlyTheCollisionAndDiscardsOtherChanges()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithFilesThatAreIgnoredLater(repo, ".env");
        repo.WriteFile(".env", "my secret\n");
        repo.WriteFile(".gitignore", ".env\nbin/\n*.tmp\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
        Assert.DoesNotContain(".gitignore", StashedPaths(repo));
    }

    [Fact]
    public async Task UndoBackupAsync_StagedRemovalOfIgnoredFile_KeepsTheContent()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile(".env", "committed\n");
        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("rm", "--cached", "--quiet", ".env");
        repo.WriteFile(".gitignore", ".env\n");
        repo.WriteFile(".env", "my secret\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_NoCollision_LeavesIgnoredFilesAndMakesNoStash(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithFilesThatAreIgnoredLater(repo, ".env");
        repo.WriteFile("bin/out.txt", "build output\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(stash);
        Assert.Equal("build output\n", Read(repo, "bin/out.txt"));
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_StashFails_DoesNotReset(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithFilesThatAreIgnoredLater(repo, ".env");
        repo.WriteFile(".env", "my secret\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "index.lock"), string.Empty);

        await Assert.ThrowsAsync<GitException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("my secret\n", Read(repo, ".env"));
    }

    [Fact]
    public async Task UndoBackupAsync_IgnoredRepositoryInTheWay_RefusesBeforeAnyChange()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupWithFilesThatAreIgnoredLater(repo, "data");
        repo.WriteFile("data/nested/file.txt", "mine\n");
        repo.Run("init", "--quiet", "data/nested");
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "data/\n");
        repo.WriteFile("new.txt", "untracked\n");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("mine\n", Read(repo, "data/nested/file.txt"));
        Assert.Equal("untracked\n", Read(repo, "new.txt"));
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoBackupAsync_IgnoredTrackedFileRenamedByCase_Restores(bool changed)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        if (await CreateCaseRenameAsync(repo, operations) is not { } backup)
        {
            return;
        }

        if (changed)
        {
            repo.WriteFile("app.cfg", "my change\n");
        }

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("old\n", Read(repo, "app.cfg"));
        Assert.Equal(changed, stash is not null);
        if (changed)
        {
            Assert.Equal("my change\n", repo.Run("show", "stash@{0}:app.cfg").StandardOutput);
        }
    }

    [Fact]
    public async Task UndoBackupAsync_IgnoredTrackedFileRenamedByCaseAndStashFails_KeepsTheIndex()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        if (await CreateCaseRenameAsync(repo, operations) is not { } backup)
        {
            return;
        }

        repo.WriteFile("app.cfg", "my change\n");
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "refs", "stash.lock"), string.Empty);
        var index = repo.Run("ls-files", "--stage").StandardOutput;

        await Assert.ThrowsAsync<GitException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(index, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Equal("my change\n", Read(repo, "app.cfg"));
    }

    /// <summary>The backup tracks "App.cfg", HEAD tracks "app.cfg". Null on a case-sensitive file system.</summary>
    private static async Task<string?> CreateCaseRenameAsync(TempRepo repo, RewriteOps operations)
    {
        repo.WriteFile("App.cfg", "old\n");
        repo.Commit("First");
        if (!File.Exists(Path.Combine(repo.RepoPath, "APP.CFG")))
        {
            return null;
        }

        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        repo.Run("mv", "-f", "App.cfg", "app.cfg");
        repo.WriteFile(".gitignore", "*.cfg\n");
        repo.Commit("Second");
        return backup.RefName;
    }

    /// <summary>The backup tracks the files. The next commit removes them and ignores some of them.</summary>
    private static string CreateBackupWithFilesThatAreIgnoredLater(TempRepo repo, params string[] files) =>
        SharedStart.CopyTo(repo, $"{nameof(RestoreIgnoredFilesTests)} {string.Join('|', files)}", start =>
        {
            foreach (var file in files)
            {
                start.WriteFile(file, $"old {file}\n");
            }

            start.Commit("First");
            var backup = new RewriteOps(start.Runner).CreateBackupAsync(start.RepoPath).GetAwaiter().GetResult();
            foreach (var file in files)
            {
                File.Delete(Path.Combine(start.RepoPath, file));
            }

            start.WriteFile(".gitignore", ".env\n*.cfg\nbin/\n");
            start.Commit("Second");
            return backup.RefName;
        });

    private static string Read(TempRepo repo, string path) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, path));

    // "stash push --all" keeps an untracked file in the third parent of the stash commit.
    private static string ReadStashed(TempRepo repo, string path)
    {
        var tree = repo.Run("ls-tree", "--name-only", "stash@{0}", "--", path).StandardOutput.Length > 0
            ? "stash@{0}"
            : "stash@{0}^3";
        return repo.Run("show", $"{tree}:{path}").StandardOutput;
    }

    private static string StashedPaths(TempRepo repo) =>
        repo.Run("stash", "show", "--name-only", "--include-untracked", "stash@{0}").StandardOutput;
}
