using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteBackupStashTests
{
    [Fact]
    public async Task UndoBackupAsync_StashLocalChanges_KeepsTrackedAndUntrackedChanges()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        repo.WriteFile("file.txt", "local edit\n");
        repo.WriteFile("new.txt", "untracked text\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            repo.Run("rev-parse", backup).StandardOutput,
            repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
        var entry = Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.NotNull(stash);
        Assert.StartsWith("Woodpile: before restoring ", stash);
        Assert.Contains(stash, entry.Message);
        var diff = repo.Run("stash", "show", "-p", "--include-untracked", "stash@{0}").StandardOutput;
        Assert.Contains("+local edit", diff);
        Assert.Contains("+untracked text", diff);
    }

    [Fact]
    public async Task UndoBackupAsync_UntrackedHiddenByConfig_StillStashesThem()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        repo.Run("config", "status.showUntrackedFiles", "no");
        repo.WriteFile("new.txt", "untracked text\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(stash);
        Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_CleanTree_CreatesNoStash()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        Assert.False(await operations.HasLocalChangesAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(stash);
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_WithoutStash_DiscardsLocalChanges()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        repo.WriteFile("file.txt", "local edit\n");

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(stash);
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Empty(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HasLocalChangesAsync_ShowStashEnabled_CleanTreeHasNoChanges()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        CreateBackupBehindHead(repo);
        repo.WriteFile("file.txt", "stashed\n");
        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, "earlier", cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("config", "status.showStash", "true");

        Assert.False(await operations.HasLocalChangesAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_CleanTreeWithOlderStash_ReturnsNull()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        repo.WriteFile("file.txt", "stashed\n");
        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, "earlier", cancellationToken: TestContext.Current.CancellationToken);

        var stash = await operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(stash);
        Assert.Single(await new StashOps(repo.Runner).ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UndoBackupAsync_ResetFailsAfterStash_ReportsTheStash()
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        var backup = CreateBackupBehindHead(repo);
        repo.WriteFile("file.txt", "local edit\n");
        string? reported = null;

        await Assert.ThrowsAsync<GitException>(() => operations.UndoBackupAsync(repo.RepoPath, backup, stashLocalChanges: true, onStashed: name =>
            {
                reported = name;
                // A lock file makes the reset fail after the stash is made.
                File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "index.lock"), string.Empty);
            }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith("Woodpile: before restoring ", reported);
    }

    private static string CreateBackupBehindHead(TempRepo repo) =>
        SharedStart.CopyTo(repo, nameof(RewriteBackupStashTests), start =>
        {
            start.WriteFile("file.txt", "one\n");
            start.Commit("First");
            var backup = new RewriteOps(start.Runner).CreateBackupAsync(start.RepoPath).GetAwaiter().GetResult();
            start.WriteFile("file.txt", "two\n");
            start.Commit("Second");
            return backup.RefName;
        });
}
