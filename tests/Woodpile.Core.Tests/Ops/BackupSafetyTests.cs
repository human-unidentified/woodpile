using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class BackupSafetyTests
{
    [Fact]
    public async Task Amend_CreatesBackupRefOfPreviousHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var originalHead = Head(repo);
        repo.WriteFile("staged.txt", "new\n");
        repo.Run("add", "staged.txt");

        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Amended first", amend: true);

        var backup = Assert.Single(Backups(repo));
        Assert.StartsWith("refs/woodpile/backup/", backup.RefName);
        Assert.Equal(originalHead, backup.Sha);
        Assert.NotEqual(originalHead, Head(repo));
    }

    [Theory]
    [InlineData(ResetMode.Soft)]
    [InlineData(ResetMode.Mixed)]
    [InlineData(ResetMode.Hard)]
    public async Task Reset_CreatesBackupRefOfPreviousHead(ResetMode mode)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);

        await new MergeOps(repo.Runner).ResetAsync(repo.RepoPath, first, mode);

        Assert.Equal(first, Head(repo));
        var backup = Assert.Single(Backups(repo));
        Assert.StartsWith("refs/woodpile/backup/", backup.RefName);
        Assert.Equal(second, backup.Sha);
    }

    [Fact]
    public async Task ResetWithBackup_CreatesSingleBackupRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);

        var result = await new RewriteOps(repo.Runner).ResetWithBackupAsync(repo.RepoPath, first, ResetMode.Mixed);

        Assert.Equal(first, Head(repo));
        var backup = Assert.Single(Backups(repo));
        Assert.Equal(result.RefName, backup.RefName);
        Assert.Equal(second, backup.Sha);
    }

    [Fact]
    public async Task FailedRebase_KeepsBackupRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var originalHead = Head(repo);
        var target = repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();
        var missingEditor = Path.Combine(repo.RepoPath, "missing-editor");

        var operations = new RewriteOps(repo.Runner);
        await Assert.ThrowsAsync<GitException>(() => operations.RewordAsync(
            repo.RepoPath,
            target,
            "Rewritten second\n",
            missingEditor));

        var backup = Assert.Single(Backups(repo));
        Assert.Equal(originalHead, backup.Sha);
    }

    [Fact]
    public async Task SuccessfulReword_KeepsBackupRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var originalHead = Head(repo);
        var target = repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();

        var result = await new RewriteOps(repo.Runner).RewordAsync(
            repo.RepoPath,
            target,
            "Rewritten second\n",
            AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        var backup = Assert.Single(Backups(repo));
        Assert.Equal(result.Backup.RefName, backup.RefName);
        Assert.Equal(originalHead, backup.Sha);
        Assert.NotEqual(originalHead, Head(repo));
    }

    private static (string RefName, string Sha)[] Backups(TempRepo repo)
    {
        var output = repo.Run(
            "for-each-ref",
            "--format=%(refname)%00%(objectname)",
            "refs/woodpile/backup/").StandardOutput;
        return output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\0'))
            .Select(parts => (RefName: parts[0], Sha: parts[1]))
            .ToArray();
    }

    private static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
