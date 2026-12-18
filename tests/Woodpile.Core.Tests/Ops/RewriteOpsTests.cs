using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RewriteOpsTests
{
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
        Assert.Contains(backups, item => item.RefName == backup.RefName && item.Branch == "feature-demo");

        await operations.UndoBackupAsync(repo.RepoPath, backup.RefName);
        Assert.Equal(originalHead, Head(repo));
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")).Replace("\r\n", "\n"));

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
    public async Task ServiceEditors_RewordCommitDuringInteractiveRebase()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var target = Head(repo);
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");

        var executable = AppExecutableLocator.Locate();
        var planJson = RewriteOps.SerializePlan(new RewritePlan(target, "reword"));
        var messageFile = Path.Combine(Path.GetTempPath(), $"woodpile-rebase-msg-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(messageFile, "Rewritten second\n");
        try
        {
            var environment = new Dictionary<string, string>
            {
                ["GIT_SEQUENCE_EDITOR"] = RewriteOps.FormatEditorCommand(executable, "--seq-edit"),
                ["GIT_EDITOR"] = RewriteOps.FormatEditorCommand(executable, "--msg-edit"),
                ["WOODPILE_REBASE_PLAN"] = planJson,
                ["WOODPILE_REBASE_MSG_FILE"] = messageFile,
            };
            var parent = repo.Run("rev-parse", $"{target}^").StandardOutput.Trim();

            var result = await repo.Runner.RunAsync(
                repo.RepoPath,
                ["rebase", "-i", "--rebase-merges", parent],
                new GitOptions { AdditionalEnvironment = environment });

            Assert.Equal(0, result.ExitCode);
            var subjects = repo.Run("log", "--reverse", "--format=%s")
                .StandardOutput
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(["First", "Rewritten second", "Third"], subjects);
            Assert.Equal(
                "three\n",
                File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")).Replace("\r\n", "\n"));
        }
        finally
        {
            if (File.Exists(messageFile))
            {
                File.Delete(messageFile);
            }
        }
    }

    private static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
