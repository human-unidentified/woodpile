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

    [Fact]
    public void KindText_NamesDiscardedEdits()
    {
        var backup = new RewriteBackup(
            "refs/woodpile/backup/discard/20261230-120000", "0123456789abcdef", DateTimeOffset.Now, "main", "subject", BackupKind.Discard);

        Assert.Equal("Discarded edits", RewriteBackupText.KindText(backup));
    }

    [Theory]
    [InlineData(BackupKind.Discard, "main: 2 files, woodpile discard backup 20261230-120000", "main: 2 files")]
    [InlineData(BackupKind.Branch, "Add a file", "main: Add a file")]
    [InlineData(BackupKind.Head, "Add a file, woodpile discard backup 1", "Add a file, woodpile discard backup 1")]
    public void Description_LeavesOutTheStoredStamp(BackupKind kind, string subject, string shown)
    {
        var backup = new RewriteBackup("refs/woodpile/backup/x", "0123456789abcdef", DateTimeOffset.Now, "main", subject, kind);

        Assert.Equal(shown, RewriteBackupText.Description(backup));
    }

    [Theory]
    [InlineData(BackupKind.Head, true)]
    [InlineData(BackupKind.Discard, true)]
    [InlineData(BackupKind.Branch, false)]
    [InlineData(BackupKind.Stash, false)]
    public void RestoreBackup_DuringAnOperation_IsBlockedOnlyWhenItResetsTheBranchOrWritesFiles(BackupKind kind, bool blocked)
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
        Assert.Contains("Delete that worktree", DisabledActionRules.DeleteBranchBlockedReason(false, new BranchWorktree("wt", IsMissing: false)));
        Assert.Contains("Prune", DisabledActionRules.DeleteBranchBlockedReason(false, new BranchWorktree("wt", IsMissing: true)));
        Assert.Contains("Open that worktree", DisabledActionRules.CheckoutBlockedReason(false, new BranchWorktree("wt", IsMissing: false)));
        Assert.Contains("Prune", DisabledActionRules.CheckoutBlockedReason(false, new BranchWorktree("wt", IsMissing: true)));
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

    [Fact]
    public void OpenSnapshot_ExplainsFoldersSubmodulesLinksAndMissingCommit()
    {
        var folder = new RepositoryFileSnapshot("/repo", "sha", "oid", "dir", null, TreeEntryKind.Tree);
        var submodule = folder with { Kind = TreeEntryKind.Submodule };
        var link = folder with { Kind = TreeEntryKind.Symlink };
        var deleted = folder with { Kind = TreeEntryKind.Blob, Path = "a.txt", Oid = string.Empty };
        var comparison = folder with { Kind = TreeEntryKind.Blob, Path = "a.txt", CommitSha = string.Empty };
        var file = folder with { Kind = TreeEntryKind.Blob, Path = "a.txt" };

        Assert.Contains("Select a file", DisabledActionRules.OpenSnapshotBlockedReason(folder)!);
        Assert.Contains("Submodules", DisabledActionRules.OpenSnapshotBlockedReason(submodule)!);
        Assert.Contains("Symbolic links", DisabledActionRules.OpenSnapshotBlockedReason(link)!);
        Assert.Contains("does not exist at this commit", DisabledActionRules.OpenSnapshotBlockedReason(deleted)!);
        Assert.Contains("Select one commit", DisabledActionRules.OpenSnapshotBlockedReason(comparison)!);
        Assert.Null(DisabledActionRules.OpenSnapshotBlockedReason(file));
        Assert.Contains("not available", DisabledActionRules.OpenSnapshotBlockedReason(file, repositoryAvailable: false)!);
    }

    [Fact]
    public void OpenInEditor_NeedsTheHeadCommitAndASafeWorkingFile()
    {
        var snapshot = new RepositoryFileSnapshot("/repo", "head", "oid", "a.txt", null, TreeEntryKind.Blob);
        var working = WorkingFileCheck.Ok("/repo/a.txt");
        var missing = WorkingFileCheck.Fail(RepositoryPathSafety.MissingFileReason);

        Assert.Null(DisabledActionRules.OpenInEditorBlockedReason(snapshot, "head", working));
        Assert.Contains("current HEAD", DisabledActionRules.OpenInEditorBlockedReason(snapshot, "other", working)!);
        Assert.Equal(RepositoryPathSafety.MissingFileReason, DisabledActionRules.OpenInEditorBlockedReason(snapshot, "head", missing));
        Assert.Null(DisabledActionRules.OpenInEditorBlockedReason(
            RepositoryFileSnapshot.WorkingCopy("/repo", "a.txt"), "anything", working));
    }

    [Fact]
    public void CopyCommitSha_IsBlockedForAComparisonOrWithoutACommit()
    {
        Assert.Null(DisabledActionRules.CopyCommitShaBlockedReason(hasCommitSha: true, isComparison: false));
        Assert.NotNull(DisabledActionRules.CopyCommitShaBlockedReason(hasCommitSha: true, isComparison: true));
        Assert.NotNull(DisabledActionRules.CopyCommitShaBlockedReason(hasCommitSha: false, isComparison: false));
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

    [Theory]
    [InlineData(true, "origin/x", true, 0, 1, "This is the current branch. Use Pull.")]
    [InlineData(false, "", false, 0, 0, DisabledActionRules.NoUpstreamReason)]
    [InlineData(false, "side", false, 0, 1, "The upstream is not a branch on a remote.")]
    [InlineData(false, "origin/x", true, 1, 1, "The branches diverged. Check out this branch, then merge or rebase.")]
    [InlineData(false, "origin/x", true, 1, 0, "The branch already has all commits of origin/x.")]
    [InlineData(false, "origin/x", true, 0, 1, null)]
    public void FastForwardBlockedReason_NamesWhatIsInTheWay(
        bool isCurrent, string upstream, bool onRemote, int ahead, int behind, string? expected) =>
        Assert.Equal(
            expected,
            DisabledActionRules.FastForwardBlockedReason(isCurrent, upstream, onRemote, upstreamDeleted: false, ahead, behind));
}
