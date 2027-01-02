using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewordTests
{
    [Fact]
    public async Task RewordAsync_ThirdFromEnd_ChangesMessageAndUndoRestoresHead()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var originalHead = Head(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(repo.RepoPath, target, "Second rewritten\n", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
        Assert.NotEqual(originalHead, Head(repo));
        var backupRefs = repo.Run("for-each-ref", "--format=%(refname) %(objectname)", "refs/woodpile/backup/")
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([$"{result.Backup.RefName} {originalHead}"], backupRefs);
        await operations.UndoBackupAsync(repo.RepoPath, result.Backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(originalHead, Head(repo));
    }

    [Fact]
    public async Task RewordAsync_PreservesHashLinesInBody()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(repo.RepoPath, target, "Second rewritten\n\n#123 fixes the bug\n", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        var body = repo.Run("log", "-1", "--format=%B", "HEAD~2").StandardOutput;
        Assert.Contains("#123 fixes the bug", body);
    }

    [Fact]
    public async Task RewordAsync_EarlierCommit_AutostashesTrackedChangesAndKeepsUntracked()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        repo.WriteFile("file.txt", "user edit\n");
        repo.WriteFile("notes.txt", "untracked\n");
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(repo.RepoPath, target, "Second rewritten\n", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Null(result.AutostashConflictMessage);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("user edit\n", ReadText(repo, "file.txt"));
        Assert.Equal("untracked\n", ReadText(repo, "notes.txt"));
        Assert.Equal(string.Empty, repo.Run("stash", "list").StandardOutput.Trim());
    }

    [Fact]
    public async Task RewordAsync_RootCommit_ChangesMessageOfFirstCommit()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var root = repo.Run("rev-list", "--max-parents=0", "HEAD").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(repo.RepoPath, root, "First rewritten\n", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First rewritten", "Second", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
    }
}
