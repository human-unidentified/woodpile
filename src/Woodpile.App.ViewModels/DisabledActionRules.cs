using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class DisabledActionRules
{
    public static string? DeleteBranchBlockedReason(bool isCurrentBranch) =>
        isCurrentBranch ? "Cannot delete the current branch. Switch to another branch first." : null;

    /// <param name="operationReason">Why the current branch cannot be reset now. Only a history backup resets it.</param>
    public static string? RestoreBackupBlockedReason(RewriteBackup backup, IEnumerable<string> localBranches, string? operationReason) =>
        backup.Kind switch
        {
            BackupKind.Head => operationReason,
            BackupKind.Branch when localBranches.Contains(backup.Branch, StringComparer.Ordinal) =>
                $"A branch named {backup.Branch} already exists",
            _ => null,
        };

    public static string? DiscardBlockedReason(bool anyFileStaged, bool singleFile = false, bool anyFileInConflict = false) =>
        anyFileInConflict ? "Resolve the conflicts first."
        : !anyFileStaged ? null
        : singleFile ? "This file is staged. Unstage it before you discard."
        : "Some files are staged. Unstage them before you discard.";

    public static string? CommitBlockedReason(bool hasStagedFiles, bool amend, string message, string? messageRuleReason) =>
        !hasStagedFiles && !amend ? "No files are staged. Stage a file first."
        : string.IsNullOrWhiteSpace(message) ? "Write a commit message first."
        : messageRuleReason;

    public static string? PartialChangeBlockedReason(bool hasDecodingErrors, bool hidesChanges = false) =>
        hidesChanges ? Woodpile.Git.Ops.PartialChangeOps.HiddenChangesReason :
        hasDecodingErrors ? "This file is not UTF-8. Stage or discard the whole file." : null;

    public static string? LinkLinesBlockedReason(bool isSymbolicLink) =>
        isSymbolicLink ? Woodpile.Git.Ops.PartialChangeOps.LinkLinesReason : null;

    public static string? TypeChangeBlockedReason(bool isTypeChange) =>
        isTypeChange ? Woodpile.Git.Ops.PartialChangeOps.TypeChangeReason : null;

    public const int MaxFilesToOpen = 10;

    public static string? OpenFilesBlockedReason(int fileCount) =>
        fileCount > MaxFilesToOpen ? $"Open {MaxFilesToOpen} files or fewer at once." : null;

    public static string? ExpandAllBlockedReason(bool allExpanded) =>
        allExpanded ? "This folder and all folders inside it are already open." : null;

    public static string? CollapseAllBlockedReason(bool allCollapsed) =>
        allCollapsed ? "This folder and all folders inside it are already closed." : null;

    public static string? AmendBlockedReason(bool hasNoCommits) =>
        hasNoCommits ? "The repository has no commits yet." : null;

    public const string FixupRootCommitHint = "The first commit has no previous commit to squash into.";

    public const string WorktreeTabBusyHint = "An operation is running in this worktree tab";

    public static string DeletedUpstreamReason(string upstream) =>
        $"The upstream branch {upstream} does not exist on the remote. Push the branch to create it, or track another branch.";

    public static string? RewriteBlockedReason(bool repositoryHasOperation) =>
        repositoryHasOperation ? "Finish or abort the current merge/rebase before rewriting history." : null;

    public const string FileHistoryComparisonHint =
        "File history in Browse files is available for one commit. Select one commit to open it.";

    public static string? FileHistoryAtCommitBlockedReason(bool isComparison, bool hasCommit) =>
        isComparison ? FileHistoryComparisonHint
        : !hasCommit ? "The selected commit is not available."
        : null;
}
