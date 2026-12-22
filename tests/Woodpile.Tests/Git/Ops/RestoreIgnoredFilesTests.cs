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
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, ".env", OddName);
        repo.WriteFile(".env", "my secret\n");
        repo.WriteFile(OddName, "my config\n");
        repo.WriteFile("bin/out.txt", "build output\n");
        string? reported = null;

        var stash = await operations.UndoBackupAsync(
            repo.RepoPath, backup, stashLocalChanges, name => reported = name);

        Assert.Equal("old .env\n", Read(repo, ".env"));
        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
        Assert.Equal("my config\n", ReadStashed(repo, OddName));
        Assert.Equal("build output\n", Read(repo, "bin/out.txt"));
        Assert.NotNull(stash);
        Assert.Equal(stash, reported);
        var entry = Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath));
        Assert.Contains(stash, entry.Message);
        Assert.DoesNotContain("bin/out.txt", StashedPaths(repo));
    }

    [Fact]
    public async Task UndoBackupAsync_WithoutStash_StashesOnlyTheCollisionAndDiscardsOtherChanges()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, ".env");
        repo.WriteFile(".env", "my secret\n");
        repo.WriteFile(".gitignore", ".env\nbin/\n*.tmp\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false);

        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
        Assert.DoesNotContain(".gitignore", StashedPaths(repo));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_IgnoredFileInFolderThatTheBackupHasAsFile_IsStashed(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, "data");
        repo.WriteFile("data/local.log", "my log\n");
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "*.log\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges);

        Assert.Equal("old data\n", Read(repo, "data"));
        Assert.Equal("my log\n", ReadStashed(repo, "data/local.log"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_IgnoredFileThatTheBackupHasAsFolder_IsStashed(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, "local/a.txt");
        Directory.Delete(Path.Combine(repo.RepoPath, "local"), recursive: false);
        repo.WriteFile("local", "my file\n");
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "local\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges);

        Assert.Equal("old local/a.txt\n", Read(repo, "local/a.txt"));
        Assert.Equal("my file\n", ReadStashed(repo, "local"));
    }

    [Fact]
    public async Task UndoBackupAsync_StagedRemovalOfIgnoredFile_KeepsTheContent()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile(".env", "committed\n");
        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        repo.Run("rm", "--cached", "--quiet", ".env");
        repo.WriteFile(".gitignore", ".env\n");
        repo.WriteFile(".env", "my secret\n");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true);

        Assert.Equal("my secret\n", ReadStashed(repo, ".env"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_NoCollision_LeavesIgnoredFilesAndMakesNoStash(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, ".env");
        repo.WriteFile("bin/out.txt", "build output\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges);

        Assert.Null(stash);
        Assert.Equal("build output\n", Read(repo, "bin/out.txt"));
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoBackupAsync_StashFails_DoesNotReset(bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, ".env");
        repo.WriteFile(".env", "my secret\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "index.lock"), string.Empty);

        await Assert.ThrowsAsync<GitException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges));

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("my secret\n", Read(repo, ".env"));
    }

    [Fact]
    public async Task UndoBackupAsync_IgnoredRepositoryInTheWay_RefusesBeforeAnyChange()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = await CreateBackupWithFilesThatAreIgnoredLaterAsync(repo, operations, "data");
        repo.WriteFile("data/nested/file.txt", "mine\n");
        repo.Run("init", "--quiet", "data/nested");
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "data/\n");
        repo.WriteFile("new.txt", "untracked\n");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true));

        Assert.Equal("mine\n", Read(repo, "data/nested/file.txt"));
        Assert.Equal("untracked\n", Read(repo, "new.txt"));
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath));
    }

    /// <summary>The backup tracks the files. The next commit removes them and ignores some of them.</summary>
    private static async Task<string> CreateBackupWithFilesThatAreIgnoredLaterAsync(
        TempRepo repo,
        RewriteOps operations,
        params string[] files)
    {
        foreach (var file in files)
        {
            repo.WriteFile(file, $"old {file}\n");
        }

        repo.Commit("First");
        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        foreach (var file in files)
        {
            File.Delete(Path.Combine(repo.RepoPath, file));
        }

        repo.WriteFile(".gitignore", ".env\n*.cfg\nbin/\n");
        repo.Commit("Second");
        return backup.RefName;
    }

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
