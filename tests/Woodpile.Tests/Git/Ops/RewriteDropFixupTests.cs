using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteDropFixupTests
{
    [Fact]
    public async Task DropAsync_AutostashConflict_ReturnsConflictMessageAndLeavesStash()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Change");
        var target = Head(repo);
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Other");
        repo.WriteFile("file.txt", "user edit\n");
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.NotNull(result.AutostashConflictMessage);
        Assert.Contains("resulted in conflicts", result.AutostashConflictMessage, StringComparison.Ordinal);
        Assert.Contains("autostash", repo.Run("stash", "list").StandardOutput);
        Assert.Contains("<<<<<<<", ReadText(repo, "file.txt"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DropAsync_TokenCancelledBeforeStart_LeavesNoBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Change");
        var target = Head(repo);
        var operations = new RewriteOps(repo.Runner);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: cancellation.Token));

        Assert.Empty(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(target, Head(repo));
    }

    [Fact]
    public async Task FixupAsync_SquashesIntoPreviousKeepingPreviousMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("one.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("two.txt", "two\n");
        repo.Commit("Second");
        repo.WriteFile("three.txt", "three\n");
        repo.Commit("Third");
        var target = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.FixupAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second"], Subjects(repo));
        Assert.Equal("two\n", ReadText(repo, "two.txt"));
        Assert.Equal("three\n", ReadText(repo, "three.txt"));
    }

    [Fact]
    public async Task DropAsync_RemovesCommitAndItsChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("drop.txt", "drop\n");
        repo.Commit("Second");
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var target = repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Third"], Subjects(repo));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "drop.txt")));
        Assert.Equal("three\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task DropAsync_WhenLaterCommitConflicts_StopsRebaseAndKeepsBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("One");
        var target = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Two");
        var originalHead = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.HasConflicts);
        Assert.Equal(RepoState.Rebasing, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(result.Backup.RefName, backup.RefName);
        Assert.Equal(originalHead, backup.Sha);

        await new MergeOps(repo.Runner).AbortAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(originalHead, Head(repo));
    }

    [Fact]
    public async Task FixupAsync_RootCommit_ThrowsAndCreatesNoBackup()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var root = repo.Run("rev-list", "--max-parents=0", "HEAD").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            operations.FixupAsync(repo.RepoPath, root, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(["First", "Second", "Third", "Fourth"], Subjects(repo));
    }
}
