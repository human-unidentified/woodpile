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
        var backup = (await operations.CreateBackupAsync(repo.RepoPath)).RefName;
        repo.Run("rm", "--quiet", committed);
        repo.Commit("Second");
        repo.WriteFile(untracked, "mine\n");
        repo.WriteFile("keep.txt", "edit\n");
        repo.WriteFile("other.txt", "other\n");

        var scan = await operations.ScanRestoreAsync(repo.RepoPath, backup, stashLocalChanges);
        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges);

        Assert.Equal([listed], scan.Files);
        Assert.NotNull(stash);
        Assert.Equal("old\n", Read(repo, committed));
        Assert.Equal("mine\n", repo.Run("show", $"stash@{{0}}^3:{untracked}").StandardOutput);
        Assert.Equal(!stashLocalChanges, File.Exists(Path.Combine(repo.RepoPath, "other.txt")));
    }

    private static string Read(TempRepo repo, string path) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, path)).ReplaceLineEndings("\n");
}
