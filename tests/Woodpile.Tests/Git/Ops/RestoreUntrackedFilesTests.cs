using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RestoreUntrackedFilesTests
{
    [Theory]
    [InlineData("notes.txt", "notes.txt", "notes.txt", false)]
    [InlineData("notes.txt", "notes.txt", "notes.txt", true)]
    [InlineData("dir", "dir/my [1].txt", "dir/", true)]
    [InlineData("dir", "dir/my [1].txt", "dir/", false)]
    [InlineData("dir/a.txt", "dir", "dir", false)]
    public async Task UndoBackupAsync_UntrackedFileInTheWay_IsListedAndStashed(
        string committed, string untracked, string listed, bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile(committed, "old\n");
        repo.WriteFile("keep.txt", "keep\n");
        repo.Commit("First");
        var backup = (await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).RefName;
        repo.Run("rm", "--quiet", committed);
        repo.Commit("Second");
        repo.WriteFile(untracked, "mine\n");
        repo.WriteFile("keep.txt", "edit\n");
        repo.WriteFile("other.txt", "other\n");

        var scan = await operations.ScanRestoreAsync(repo.RepoPath, backup, stashLocalChanges, TestContext.Current.CancellationToken);
        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([listed], scan.Files);
        Assert.NotNull(stash);
        Assert.Equal("old\n", Read(repo, committed));
        Assert.Equal("mine\n", repo.Run("show", $"stash@{{0}}^3:{untracked}").StandardOutput);
        Assert.Equal(!stashLocalChanges, File.Exists(Path.Combine(repo.RepoPath, "other.txt")));
    }

    [Theory]
    [InlineData("new.txt", true)]
    [InlineData("new.txt", false)]
    [InlineData("dir/new.txt", true)]
    [InlineData("dir/new.txt", false)]
    public async Task UndoBackupAsync_IntentToAddFile_IsKeptInTheStash(string added, bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile("dir", "old\n");
        repo.WriteFile("keep.txt", "keep\n");
        repo.Commit("First");
        var backup = (await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).RefName;
        repo.Run("rm", "--quiet", "dir");
        repo.Commit("Second");
        repo.WriteFile(added, "mine\n");
        repo.Run("add", "--intent-to-add", added);
        repo.WriteFile("keep.txt", "edit\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(stash);
        Assert.Equal("old\n", Read(repo, "dir"));
        Assert.Equal("mine\n", repo.Run("show", $"stash@{{0}}:{added}").StandardOutput);
        Assert.Equal(stashLocalChanges ? "edit\n" : "keep\n", repo.Run("show", "stash@{0}:keep.txt").StandardOutput);
    }

    [Theory]
    [InlineData("lib", "lib", true)]
    [InlineData("lib", "lib", false)]
    [InlineData("lib", "lib/child", true)]
    public async Task ScanRestoreAsync_FileWhereASubmoduleIs_IsRefused(
        string committed, string submodule, bool stashLocalChanges)
    {
        using var library = new TempRepo();
        library.WriteFile("lib.txt", "lib\n");
        library.Commit("Library");
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile(committed, "old\n");
        repo.Commit("First");
        var backup = (await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).RefName;
        repo.Run("rm", "--quiet", committed);
        repo.Run("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", library.RepoPath, submodule);
        repo.Commit("Second");

        var scan = await operations.ScanRestoreAsync(repo.RepoPath, backup, stashLocalChanges, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            $"{submodule} is a submodule and the backup has a file there. Move the folder out of the repository, then try again.",
            scan.Refusal);
        Assert.Empty(repo.Run("stash", "list").StandardOutput);
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, submodule, "lib.txt")));
    }

    private static string Read(TempRepo repo, string path) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, path)).ReplaceLineEndings("\n");
}
