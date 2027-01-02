using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteBackupTests
{
    [Fact]
    public async Task UndoBackupAsync_DifferentBranch_RefusesAndDoesNotReset()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature/a");
        repo.WriteFile("file.txt", "a\n");
        repo.Commit("Feature A");
        var operations = new RewriteOps(repo.Runner);

        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("feature/a", backup.Branch);
        var listed = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Contains(listed, item => item.RefName == backup.RefName && item.Branch == "feature/a");

        repo.Checkout("main");
        repo.Run("switch", "--quiet", "-c", "feature/b");
        repo.WriteFile("file.txt", "b\n");
        repo.Commit("Feature B");
        var featureBHead = Head(repo);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("This backup belongs to branch feature/a. Checkout feature/a first.", exception.Message);
        Assert.Equal(featureBHead, Head(repo));
        Assert.Equal("b\n", ReadText(repo, "file.txt"));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_SameBranch_BacksUpCurrentTipAndResets()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.Run("switch", "--quiet", "-c", "feature/a");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var operations = new RewriteOps(repo.Runner);

        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var currentTip = Head(repo);

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(backup.Sha, Head(repo));
        Assert.Equal("two\n", ReadText(repo, "file.txt"));
        var backups = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Contains(
            backups,
            item => item.RefName != backup.RefName && item.Sha == currentTip && item.Branch == "feature/a");
    }

    private static string ReadText(TempRepo repo, string relativePath) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, relativePath));

    private static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
