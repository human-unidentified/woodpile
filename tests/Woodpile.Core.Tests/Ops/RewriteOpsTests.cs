using Woodpile.Core.Git;
using Woodpile.Core.Infra;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RewriteOpsTests
{
    // Reword of HEAD uses "commit --amend" and never starts the editor.
    private const string UnusedEditor = "unused-editor";

    [Fact]
    public async Task CheckEligibility_LocalLinearCommits_AreRewritableAndRootIsMarked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        var third = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var firstEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, first);
        var secondEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, second);
        var thirdEligibility = await operations.CheckEligibilityAsync(repo.RepoPath, third);

        Assert.True(firstEligibility.CanRewrite);
        Assert.True(firstEligibility.IsRoot);
        Assert.True(secondEligibility.CanRewrite);
        Assert.False(secondEligibility.IsRoot);
        Assert.True(thirdEligibility.CanRewrite);
        Assert.False(thirdEligibility.IsRoot);
    }

    [Fact]
    public async Task CheckEligibility_PublishedCommit_IsNotRewritable()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.Run("update-ref", "refs/remotes/origin/main", first);
        var operations = new RewriteOps(repo.Runner);

        var published = await operations.CheckEligibilityAsync(repo.RepoPath, first);
        var local = await operations.CheckEligibilityAsync(repo.RepoPath, Head(repo));

        Assert.False(published.CanRewrite);
        Assert.Contains("remote", published.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(local.CanRewrite);
    }

    [Fact]
    public async Task CheckEligibility_CommitOnOtherBranchOrWithMergeBetween_IsNotRewritable()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Run("switch", "--quiet", "-c", "side");
        repo.WriteFile("side.txt", "side\n");
        repo.Commit("Side");
        var sideSha = Head(repo);
        repo.Checkout("main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        repo.Run("merge", "--quiet", "--no-ff", "--no-edit", "side");
        repo.WriteFile("after.txt", "after\n");
        repo.Commit("After merge");
        var afterSha = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var otherBranch = await operations.CheckEligibilityAsync(repo.RepoPath, sideSha);
        var beforeMerge = await operations.CheckEligibilityAsync(repo.RepoPath, baseSha);
        var afterMerge = await operations.CheckEligibilityAsync(repo.RepoPath, afterSha);

        Assert.False(otherBranch.CanRewrite);
        Assert.False(beforeMerge.CanRewrite);
        Assert.Contains("merge", beforeMerge.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(afterMerge.CanRewrite);
    }

    [Fact]
    public async Task CheckEligibility_UsesBoundedRemoteAndMergeQueries()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var log = new MemoryCommandLog();
        var operations = new RewriteOps(new GitRunner(repo.Runner.ExecutablePath, log));

        var eligibility = await operations.CheckEligibilityAsync(repo.RepoPath, first);

        Assert.True(eligibility.CanRewrite);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("branch"));
        var remoteQuery = Assert.Single(log.Entries, entry => entry.Arguments.Contains("for-each-ref"));
        Assert.Contains("--count=1", remoteQuery.Arguments);
        Assert.Contains("--contains", remoteQuery.Arguments);
        Assert.Contains(first, remoteQuery.Arguments);
        Assert.Contains("refs/remotes", remoteQuery.Arguments);
        var mergeQuery = Assert.Single(log.Entries, entry => entry.Arguments.Contains("--merges"));
        Assert.Contains("--max-count=1", mergeQuery.Arguments);
        Assert.Contains($"{first}..HEAD", mergeQuery.Arguments);
    }

    [Fact]
    public async Task BackupUndoAndPrune_RestoresOriginalHeadAndDeletesOldBackups()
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

        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var backups = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.Contains(backups, item => item.RefName == backup.RefName && item.Branch == "feature/demo");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName);
        Assert.Equal(originalHead, Head(repo));
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));

        await operations.DeleteBackupAsync(repo.RepoPath, backup.RefName);
        Assert.DoesNotContain(await operations.ListBackupsAsync(repo.RepoPath), item => item.RefName == backup.RefName);

        var oldRef = $"refs/woodpile/backup/{DateTime.Now.AddDays(-31):yyyyMMdd-HHmmss}-main";
        repo.Run("update-ref", oldRef, originalHead);
        var current = await operations.CreateBackupAsync(repo.RepoPath);
        var deleted = await operations.PruneOldBackupsAsync(repo.RepoPath);
        Assert.Equal(1, deleted);
        var remaining = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.DoesNotContain(remaining, item => item.RefName == oldRef);
        Assert.Contains(remaining, item => item.RefName == current.RefName);
    }

    [Fact]
    public async Task RewordAsync_ThirdFromEnd_ChangesMessageAndUndoRestoresHead()
    {
        using var repo = new TempRepo();
        await CreateFourCommitsAsync(repo);
        var originalHead = Head(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(
            repo.RepoPath,
            target,
            "Second rewritten\n",
            AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
        Assert.NotEqual(originalHead, Head(repo));
        var backupRefs = repo.Run("for-each-ref", "--format=%(refname) %(objectname)", "refs/woodpile/backup/")
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([$"{result.Backup.RefName} {originalHead}"], backupRefs);
        await operations.UndoBackupAsync(repo.RepoPath, result.Backup.RefName);
        Assert.Equal(originalHead, Head(repo));
    }

    [Fact]
    public async Task RewordAsync_PreservesHashLinesInBody()
    {
        using var repo = new TempRepo();
        await CreateFourCommitsAsync(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(
            repo.RepoPath,
            target,
            "Second rewritten\n\n#123 fixes the bug\n",
            AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        var body = repo.Run("log", "-1", "--format=%B", "HEAD~2").StandardOutput;
        Assert.Contains("#123 fixes the bug", body);
    }

    [Fact]
    public async Task RewordAsync_Head_UsesAmend()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(
            repo.RepoPath,
            Head(repo),
            "First amended\n",
            UnusedEditor);

        Assert.Equal(["First amended"], Subjects(repo));
        Assert.Equal("one\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task RewordAsync_Head_DoesNotIncludeStagedChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("staged.txt", "staged\n");
        repo.Run("add", "staged.txt");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(
            repo.RepoPath,
            Head(repo),
            "First amended\n",
            UnusedEditor);

        Assert.Equal(["First amended"], Subjects(repo));
        var changed = repo.Run("show", "--name-only", "--format=", Head(repo))
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["file.txt"], changed);
        Assert.Contains("A  staged.txt", repo.Run("status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task RewordAsync_Head_KeepsTrackedAndUntrackedWorkingChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "user edit\n");
        repo.WriteFile("notes.txt", "untracked\n");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(
            repo.RepoPath,
            Head(repo),
            "First rewritten\n",
            UnusedEditor);

        Assert.Equal(["First rewritten"], Subjects(repo));
        Assert.Equal("user edit\n", ReadText(repo, "file.txt"));
        Assert.Equal("untracked\n", ReadText(repo, "notes.txt"));
        Assert.Equal(string.Empty, repo.Run("stash", "list").StandardOutput.Trim());
    }

    [Fact]
    public async Task RewordAsync_EarlierCommit_AutostashesTrackedChangesAndKeepsUntracked()
    {
        using var repo = new TempRepo();
        await CreateFourCommitsAsync(repo);
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
        repo.WriteFile("file.txt", "user edit\n");
        repo.WriteFile("notes.txt", "untracked\n");
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(
            repo.RepoPath,
            target,
            "Second rewritten\n",
            AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.Null(result.AutostashConflictMessage);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("user edit\n", ReadText(repo, "file.txt"));
        Assert.Equal("untracked\n", ReadText(repo, "notes.txt"));
        Assert.Equal(string.Empty, repo.Run("stash", "list").StandardOutput.Trim());
    }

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

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.NotNull(result.AutostashConflictMessage);
        Assert.Contains("resulted in conflicts", result.AutostashConflictMessage, StringComparison.Ordinal);
        Assert.Contains("autostash", repo.Run("stash", "list").StandardOutput);
        Assert.Contains("<<<<<<<", ReadText(repo, "file.txt"), StringComparison.Ordinal);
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

        var result = await operations.FixupAsync(repo.RepoPath, target, AppExecutableLocator.Locate());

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

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Third"], Subjects(repo));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "drop.txt")));
        Assert.Equal("three\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task ResetWithBackupAsync_CreatesBackupBeforeReset()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);
        var operations = new RewriteOps(repo.Runner);

        var backup = await operations.ResetWithBackupAsync(repo.RepoPath, first, ResetMode.Mixed);

        Assert.Equal(first, Head(repo));
        Assert.StartsWith("refs/woodpile/backup/", backup.RefName);
        Assert.EndsWith("-main", backup.RefName);
        Assert.Equal(second, backup.Sha);
        var backups = await operations.ListBackupsAsync(repo.RepoPath);
        Assert.Contains(backups, item => item.RefName == backup.RefName && item.Sha == second);

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName);
        Assert.Equal(second, Head(repo));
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

        var result = await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate());

        Assert.True(result.HasConflicts);
        Assert.Equal(RepoState.Rebasing, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath));
        var backup = Assert.Single(await operations.ListBackupsAsync(repo.RepoPath));
        Assert.Equal(result.Backup.RefName, backup.RefName);
        Assert.Equal(originalHead, backup.Sha);

        await new MergeOps(repo.Runner).AbortAsync(repo.RepoPath, RepoState.Rebasing);
        Assert.Equal(originalHead, Head(repo));
    }

    [Fact]
    public async Task RewordAsync_RootCommit_ChangesMessageOfFirstCommit()
    {
        using var repo = new TempRepo();
        await CreateFourCommitsAsync(repo);
        var root = repo.Run("rev-list", "--max-parents=0", "HEAD").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        var result = await operations.RewordAsync(
            repo.RepoPath,
            root,
            "First rewritten\n",
            AppExecutableLocator.Locate());

        Assert.False(result.HasConflicts);
        Assert.Equal(["First rewritten", "Second", "Third", "Fourth"], Subjects(repo));
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task FixupAsync_RootCommit_ThrowsAndCreatesNoBackup()
    {
        using var repo = new TempRepo();
        await CreateFourCommitsAsync(repo);
        var root = repo.Run("rev-list", "--max-parents=0", "HEAD").StandardOutput.Trim();
        var operations = new RewriteOps(repo.Runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            operations.FixupAsync(repo.RepoPath, root, AppExecutableLocator.Locate()));

        Assert.Empty(await operations.ListBackupsAsync(repo.RepoPath));
        Assert.Equal(["First", "Second", "Third", "Fourth"], Subjects(repo));
    }

    private static async Task CreateFourCommitsAsync(TempRepo repo)
    {
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        repo.WriteFile("file.txt", "four\n");
        repo.Commit("Fourth");
        await Task.CompletedTask;
    }

    private static string[] Subjects(TempRepo repo) =>
        repo.Run("log", "--reverse", "--format=%s")
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private static string ReadText(TempRepo repo, string relativePath) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, relativePath));

    private static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
