using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class DisabledActionRulesTests
{
    [Fact]
    public void OpenFiles_IsOffAboveTheLimit()
    {
        Assert.Null(DisabledActionRules.OpenFilesBlockedReason(10));
        Assert.NotNull(DisabledActionRules.OpenFilesBlockedReason(11));
    }

    [Theory]
    [InlineData(BackupKind.Branch, "feature/a", true)]
    [InlineData(BackupKind.Branch, "gone", false)]
    [InlineData(BackupKind.Head, "feature/a", false)]
    public void RestoreBackup_IsBlockedOnlyWhenTheDeletedBranchNameIsTaken(BackupKind kind, string name, bool blocked)
    {
        var backup = new RewriteBackup("refs/woodpile/backup/x", "0123456789abcdef", DateTimeOffset.Now, name, "subject", kind);

        var reason = DisabledActionRules.RestoreBackupBlockedReason(backup, ["main", "feature/a"], operationReason: null);

        Assert.Equal(blocked, reason is not null);
    }

    [Theory]
    [InlineData(BackupKind.Head, true)]
    [InlineData(BackupKind.Branch, false)]
    [InlineData(BackupKind.Stash, false)]
    public void RestoreBackup_DuringAnOperation_IsBlockedOnlyWhenItResetsTheBranch(BackupKind kind, bool blocked)
    {
        var backup = new RewriteBackup("refs/woodpile/backup/x", "0123456789abcdef", DateTimeOffset.Now, "gone", "subject", kind);

        var reason = DisabledActionRules.RestoreBackupBlockedReason(
            backup, ["main"], RewriteOps.UnfinishedOperationMessage);

        Assert.Equal(blocked, reason is not null);
    }

    [Fact]
    public void PartialChange_IsBlockedOnlyForAFileWithDecodingErrors()
    {
        Assert.Contains("not UTF-8", DisabledActionRules.PartialChangeBlockedReason(true));
        Assert.Null(DisabledActionRules.PartialChangeBlockedReason(false));
    }

    [Fact]
    public void DeleteBranch_IsBlockedOnlyForTheCurrentBranch()
    {
        Assert.NotNull(DisabledActionRules.DeleteBranchBlockedReason(true));
        Assert.Null(DisabledActionRules.DeleteBranchBlockedReason(false));
    }

    [Fact]
    public void Discard_IsBlockedWhenAFileIsStaged()
    {
        Assert.Contains("Unstage", DisabledActionRules.DiscardBlockedReason(true));
        Assert.Null(DisabledActionRules.DiscardBlockedReason(false));
        Assert.Equal("Resolve the conflicts first.", DisabledActionRules.DiscardBlockedReason(false, anyFileInConflict: true));
        Assert.StartsWith("This file", DisabledActionRules.DiscardBlockedReason(true, singleFile: true));
    }

    [Fact]
    public void Rewrite_IsBlockedDuringMergeOrRebase()
    {
        Assert.Contains("merge/rebase", DisabledActionRules.RewriteBlockedReason(true));
        Assert.Null(DisabledActionRules.RewriteBlockedReason(false));
    }

    [Fact]
    public void FileHistoryInBrowser_IsBlockedForAComparisonOrWithoutACommit()
    {
        Assert.Null(DisabledActionRules.FileHistoryAtCommitBlockedReason(isComparison: false, hasCommit: true));
        Assert.Equal(
            DisabledActionRules.FileHistoryComparisonHint,
            DisabledActionRules.FileHistoryAtCommitBlockedReason(isComparison: true, hasCommit: true));
        Assert.NotNull(DisabledActionRules.FileHistoryAtCommitBlockedReason(isComparison: false, hasCommit: false));
    }

    [Theory]
    [InlineData(false, false, "text", null, "No files are staged. Stage a file first.")]
    [InlineData(true, false, "  ", null, "Write a commit message first.")]
    [InlineData(false, true, "", null, "Write a commit message first.")]
    [InlineData(true, false, "text", "rule", "rule")]
    [InlineData(true, false, "text", null, null)]
    [InlineData(false, true, "text", null, null)]
    public void Commit_SaysWhyItIsBlocked(bool hasStaged, bool amend, string message, string? rule, string? expected)
    {
        Assert.Equal(expected, DisabledActionRules.CommitBlockedReason(hasStaged, amend, message, rule));
    }
}
