using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteBackupRefTests
{
    [Fact]
    public async Task CreateBackupAsync_RecordsHeadAndBranchInRefName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var originalHead = Head(repo);
        repo.Run("branch", "-M", "feature/demo");
        var operations = new RewriteOps(repo.Runner);

        var backup = await operations.CreateBackupAsync(repo.RepoPath);

        Assert.StartsWith("refs/woodpile/backup/", backup.RefName);
        Assert.Contains("feature-demo", backup.RefName);
        Assert.Equal(originalHead, backup.Sha);
        var listed = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.Contains(listed, item => item.RefName == backup.RefName && item.Branch == "feature/demo");
    }

    [Fact]
    public async Task UndoBackupAsync_RestoresHeadAndWorkingTree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var originalHead = Head(repo);
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true);

        Assert.Equal(originalHead, Head(repo));
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task DeleteBackupAsync_RemovesBackupFromList()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateBackupAsync(repo.RepoPath);

        await operations.DeleteBackupAsync(repo.RepoPath, backup.RefName);

        Assert.DoesNotContain(await operations.ListBackupsAsync(repo.RepoPath), item => item.RefName == backup.RefName);
    }

    [Fact]
    public async Task ListBackupsAsync_DoesNotDeleteOldBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var oldRef = $"refs/woodpile/backup/{DateTime.Now.AddDays(-40):yyyyMMdd-HHmmss}-main";
        repo.Run("update-ref", oldRef, Head(repo));
        var operations = new RewriteOps(repo.Runner);

        var listed = await operations.ListBackupsAsync(repo.RepoPath);

        Assert.Contains(listed, item => item.RefName == oldRef);
        Assert.Contains(oldRef, repo.Run("for-each-ref", "--format=%(refname)", "refs/woodpile/backup/").StandardOutput);
    }

    [Fact]
    public async Task PruneOldBackupsAsync_DeletesOnlyBackupsOlderThanThirtyDays()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var head = Head(repo);
        var operations = new RewriteOps(repo.Runner);
        var oldRef = $"refs/woodpile/backup/{DateTime.Now.AddDays(-31):yyyyMMdd-HHmmss}-main";
        repo.Run("update-ref", oldRef, head);
        var current = await operations.CreateBackupAsync(repo.RepoPath);

        var deleted = await operations.PruneOldBackupsAsync(repo.RepoPath);

        Assert.Equal(1, deleted);
        var remaining = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.DoesNotContain(remaining, item => item.RefName == oldRef);
        Assert.Contains(remaining, item => item.RefName == current.RefName);
    }
}
