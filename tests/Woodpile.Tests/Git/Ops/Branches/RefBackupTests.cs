using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RefBackupTests
{
    [Fact]
    public async Task ForceDeleteBranch_KeepsBackupThatRestoresTheBranch()
    {
        using var repo = new TempRepo();
        var tip = CreateUnmergedBranch(repo, "feature/a");
        var operations = new RewriteOps(repo.Runner);

        await new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "feature/a", force: true, cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.StartsWith("refs/woodpile/backup/branch/", backup.RefName);
        Assert.Equal(tip, backup.Sha);

        await operations.RestoreRefBackupAsync(repo.RepoPath, backup.RefName, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(tip, Sha(repo, "refs/heads/feature/a"));
    }

    [Fact]
    public async Task CreateRefBackup_WhenAnotherProcessTakesTheName_RetriesWithoutOverwriting()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        var first = Sha(repo, "HEAD");
        repo.WriteFile("file.txt", "next\n");
        repo.Commit("Next");
        var second = Sha(repo, "HEAD");
        var operations = new RewriteOps(repo.Runner);
        string? competingRef = null;
        operations.BeforeCreateRefBackupForTests = refName =>
        {
            if (competingRef is not null)
            {
                return;
            }

            competingRef = refName;
            repo.Run("update-ref", refName, second);
        };

        var backup = await operations.CreateRefBackupAsync(repo.RepoPath, BackupKind.Head, first, "main", TestContext.Current.CancellationToken);

        Assert.NotNull(competingRef);
        Assert.NotEqual(competingRef, backup.RefName);
        Assert.Equal(second, Sha(repo, competingRef));
        Assert.Equal(first, backup.Sha);
        Assert.Equal(first, Sha(repo, backup.RefName));
    }

    [Fact]
    public async Task DeleteMergedBranch_WithoutForce_KeepsNoBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.Branch("merged");

        await new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "merged", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ForceDeleteBranch_WhenCheckedOut_KeepsNoBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "main", force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DropStash_KeepsBackupThatRestoresTheStash()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        var operations = new RewriteOps(repo.Runner);
        await CreateStashAsync(repo, stashes, "work in progress");
        var entry = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        await stashes.DropAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.StartsWith("refs/woodpile/backup/stash/", backup.RefName);
        Assert.Equal(entry.Sha, backup.Sha);

        await operations.RestoreRefBackupAsync(repo.RepoPath, backup.RefName, cancellationToken: TestContext.Current.CancellationToken);

        var restored = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(entry.Sha, restored.Sha);
        Assert.Equal(entry.Message, restored.Message);
    }

    [Fact]
    public async Task DropStash_BlocksExternalPushBetweenBackupAndDrop()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        await CreateStashAsync(repo, stashes, "work in progress");
        var entry = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        stashes.AfterBackupBeforeDropForTests = async token =>
        {
            repo.WriteFile("file.txt", "newer\n");
            await Assert.ThrowsAsync<GitException>(
                () => stashes.CreateAsync(repo.RepoPath, "newer", cancellationToken: token));
        };

        await stashes.DropAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(entry.Sha, backup.Sha);
    }

    [Fact]
    public async Task DropStash_WhenAStashArrivesBeforeTheDrop_PutsItBack()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        await CreateStashAsync(repo, stashes, "work in progress");
        var entry = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        repo.WriteFile("file.txt", "external\n");
        var external = repo.Run("stash", "create").StandardOutput.Trim();
        // "git stash store" takes no index lock.
        stashes.AfterVerifyBeforeDropForTests = () => repo.Run("stash", "store", "-m", "external", external);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => stashes.DropAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken));

        var left = await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal([external, entry.Sha], left.Select(stash => stash.Sha));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(external, backup.Sha);
    }

    [Fact]
    public async Task DropStash_WhenTheEntryGoesAwayBeforeTheDrop_KeepsItsBackup()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        await CreateStashAsync(repo, stashes, "older");
        await CreateStashAsync(repo, stashes, "newer");
        var entries = await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        stashes.AfterVerifyBeforeDropForTests = () => repo.Run("stash", "drop", entries[0].RefName);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => stashes.DropAsync(repo.RepoPath, entries[0].RefName, expectedSha: entries[0].Sha, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(entries[1].Sha, Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Sha);
        var backups = await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Contains(backups, backup => backup.Sha == entries[0].Sha);
    }

    [Fact]
    public async Task DropStash_WithoutEntry_FailsWithoutDeleting()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        var stashes = new StashOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => stashes.DropAsync(repo.RepoPath, "stash@{0}", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("Stash list changed. Refresh and try again.", error.Message);
        Assert.Empty(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreBackup_WhenAnUntrackedFileAppearsBeforeReset_RefusesAndKeepsIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("late.txt", "old\n");
        repo.Commit("Base");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateBackupAsync(repo.RepoPath, null, TestContext.Current.CancellationToken);
        repo.Run("rm", "--quiet", "late.txt");
        repo.Commit("Remove late");
        operations.BeforeResetForTests = () => repo.WriteFile("late.txt", "new\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("Not all files in the way went into the stash. The branch was not reset.", error.Message);
        Assert.Equal("new\n", File.ReadAllText(Path.Combine(repo.RepoPath, "late.txt")));
    }

    [Fact]
    public async Task ListBackupsAsync_ReturnsKindDateAndNameOfEveryKind()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        var operations = new RewriteOps(repo.Runner);
        CreateUnmergedBranch(repo, "feature/a");
        await CreateStashAsync(repo, stashes, "work in progress");
        var before = DateTimeOffset.Now.AddSeconds(-2);

        await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        await new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "feature/a", force: true, cancellationToken: TestContext.Current.CancellationToken);
        await stashes.DropAsync(repo.RepoPath, "stash@{0}", cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("file.txt", "discarded\n");
        var discard = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        var backups = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal(4, backups.Count);
        Assert.All(backups, backup => Assert.InRange(backup.CreatedAt, before, DateTimeOffset.Now));
        Assert.Equal("main", Assert.Single(backups, backup => backup.Kind == BackupKind.Head).Branch);
        Assert.Equal("feature/a", Assert.Single(backups, backup => backup.Kind == BackupKind.Branch).Branch);
        Assert.Equal(
            "On main: work in progress",
            Assert.Single(backups, backup => backup.Kind == BackupKind.Stash).Branch);
        var discarded = Assert.Single(backups, backup => backup.Kind == BackupKind.Discard);
        Assert.Equal(discard!.RefName, discarded.RefName);
        Assert.Equal("main", discarded.Branch);
        Assert.StartsWith("refs/woodpile/backup/discard/", discarded.RefName);
        Assert.Equal(4, RewriteOps.SelectOldBackups(backups, DateTimeOffset.Now.AddMinutes(1)).Count);
    }

    [Theory]
    [InlineData(BackupKind.Branch)]
    [InlineData(BackupKind.Stash)]
    public async Task UndoBackupAsync_RefBackup_RefusesAndDoesNotReset(BackupKind kind)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        var head = Sha(repo, "HEAD");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateRefBackupAsync(repo.RepoPath, kind, head, "main", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreBranch_AfterReflogExpiry_KeepsTheFullName()
    {
        using var repo = new TempRepo();
        var tip = CreateUnmergedBranch(repo, "feature/a");
        var operations = new RewriteOps(repo.Runner);
        await new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "feature/a", force: true, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("reflog", "expire", "--expire=now", "--all");

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal("feature/a", backup.Branch);

        await operations.RestoreRefBackupAsync(repo.RepoPath, backup.RefName, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(tip, Sha(repo, "refs/heads/feature/a"));
    }

    [Fact]
    public async Task ForceDeleteBranch_TwiceInOneSecond_KeepsBothNames()
    {
        using var repo = new TempRepo();
        var tip = CreateUnmergedBranch(repo, "feature/a");
        var operations = new RewriteOps(repo.Runner);
        await operations.CreateRefBackupAsync(repo.RepoPath, BackupKind.Branch, tip, "feature/a", TestContext.Current.CancellationToken);
        await operations.CreateRefBackupAsync(repo.RepoPath, BackupKind.Branch, tip, "feature/a", TestContext.Current.CancellationToken);
        repo.Run("reflog", "expire", "--expire=now", "--all");

        var backups = await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal(2, backups.Count);
        Assert.All(backups, backup => Assert.Equal("feature/a", backup.Branch));
    }

    [Fact]
    public async Task RestoreStash_AfterReflogExpiry_UsesTheCommitSubject()
    {
        using var repo = new TempRepo();
        var stashes = new StashOps(repo.Runner);
        var operations = new RewriteOps(repo.Runner);
        await CreateStashAsync(repo, stashes, "work in progress");
        var entry = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        await stashes.DropAsync(repo.RepoPath, entry.RefName, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("reflog", "expire", "--expire=now", "--all");

        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal("On main: work in progress", backup.Branch);

        await operations.RestoreRefBackupAsync(repo.RepoPath, backup.RefName, cancellationToken: TestContext.Current.CancellationToken);

        var restored = Assert.Single(await stashes.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(entry.Sha, restored.Sha);
        Assert.Equal("On main: work in progress", restored.Message);
    }

    private static string CreateUnmergedBranch(TempRepo repo, string name) =>
        SharedStart.CopyTo(repo, $"{nameof(RefBackupTests)} {name}", start =>
        {
            start.WriteFile("file.txt", "base\n");
            start.Commit("Base");
            start.Run("switch", "--quiet", "-c", name);
            start.WriteFile("file.txt", "branch\n");
            start.Commit("On the branch");
            start.Checkout("main");
            return Sha(start, name);
        });

    private static async Task CreateStashAsync(TempRepo repo, StashOps stashes, string message)
    {
        if (!File.Exists(Path.Combine(repo.RepoPath, "file.txt")))
        {
            repo.WriteFile("file.txt", "base\n");
            repo.Commit("Base");
        }

        repo.WriteFile("file.txt", "stashed\n");
        await stashes.CreateAsync(repo.RepoPath, message);
    }

    private static string Sha(TempRepo repo, string revision) =>
        repo.Run("rev-parse", revision).StandardOutput.Trim();
}
