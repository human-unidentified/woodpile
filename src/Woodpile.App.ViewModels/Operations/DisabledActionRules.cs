using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class DisabledActionRules
{
    public static string? DeleteBranchBlockedReason(bool isCurrentBranch, BranchWorktree? worktree = null) =>
        isCurrentBranch ? "Cannot delete the current branch. Switch to another branch first."
        : OtherWorktreeReason(worktree, "Delete that worktree first, or check out another branch in it.");

    public static string? CheckoutBlockedReason(bool isCurrentBranch, BranchWorktree? worktree) =>
        isCurrentBranch ? CurrentBranchCheckoutReason : OtherWorktreeReason(worktree, "Open that worktree.");

    private static string? OtherWorktreeReason(BranchWorktree? worktree, string advice) =>
        worktree is null ? null
        : worktree.IsMissing ? $"The branch is checked out in the worktree {worktree.Path}, and that folder is missing. Use Prune missing worktrees first."
        : $"The branch is checked out in the worktree {worktree.Path}. {advice}";

    /// <param name="operationReason">Why the current branch cannot be reset now. Only a history backup resets it.</param>
    public static string? RestoreBackupBlockedReason(RewriteBackup backup, IEnumerable<string> localBranches, string? operationReason) =>
        backup.Kind switch
        {
            BackupKind.Head or BackupKind.Discard => operationReason,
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

    public const string DiscardAllWithoutCommitsReason =
        "The repository has no commits yet. Select files in the Changes view to discard them.";

    public const string FixupRootCommitHint = "The first commit has no previous commit to squash into.";

    public const string WorktreeTabBusyHint = "An operation is running in this worktree tab";

    public static string DeletedUpstreamReason(string upstream) =>
        $"The upstream branch {upstream} does not exist on the remote. Push the branch to create it, or track another branch.";

    public const string CurrentBranchCheckoutReason = "This branch is already checked out.";

    public const string CurrentBranchTargetReason = "This is the current branch.";

    public const string HeadCommitReason = "This commit is HEAD. It is checked out already.";

    public const string DetachedHeadReason = "HEAD is detached. Check out a branch first.";

    public const string NoRemoteReason = "This repository has no remote.";

    public const string NoUpstreamReason = "The branch has no upstream branch. Use Remote to push it or to track one.";

    public static string? PullBlockedReason(bool isCurrent, string? upstream, bool upstreamDeleted) =>
        !isCurrent ? "Pull works on the current branch. Check out this branch first."
        : string.IsNullOrEmpty(upstream) ? NoUpstreamReason
        : upstreamDeleted ? DeletedUpstreamReason(upstream)
        : null;

    public static string? FastForwardBlockedReason(
        bool isCurrent, string? upstream, bool onRemote, bool upstreamDeleted, int ahead, int behind,
        BranchWorktree? worktree = null) =>
        isCurrent ? "This is the current branch. Use Pull."
        : worktree is not null ? OtherWorktreeReason(worktree, "Open that worktree and use Pull.")
        : string.IsNullOrEmpty(upstream) ? NoUpstreamReason
        : upstreamDeleted ? DeletedUpstreamReason(upstream)
        : !onRemote ? "The upstream is not a branch on a remote."
        : ahead > 0 && behind > 0 ? "The branches diverged. Check out this branch, then merge or rebase."
        : behind == 0 ? $"The branch already has all commits of {upstream}."
        : null;

    public static string? PushBlockedReason(string? upstream, bool onRemote) =>
        string.IsNullOrEmpty(upstream) ? NoUpstreamReason
        : !onRemote ? "The upstream is not a branch on a remote."
        : null;

    public static string? MergeWorktreeBranchBlockedReason(string? branch, string? currentBranch) =>
        string.IsNullOrEmpty(branch) ? "The worktree is on a detached HEAD."
        : string.Equals(branch, currentBranch, StringComparison.Ordinal) ? "This is the current branch."
        : null;

    public static string? WorktreeDiffBlockedReason(bool isMain, string? branch) =>
        isMain ? "This is the main worktree."
        : string.IsNullOrEmpty(branch) ? "The worktree is on a detached HEAD."
        : null;

    public static string? WorktreeChangeBlockedReason(bool isMain, bool isMissing) =>
        isMain ? "This is the main worktree."
        : isMissing ? "The folder of this worktree is missing. Use Prune missing worktrees."
        : null;

    public static string? RewriteBlockedReason(bool repositoryHasOperation) =>
        repositoryHasOperation ? "Finish or abort the current merge/rebase before rewriting history." : null;

    public static string? InteractiveRebaseBlockedReason(bool repositoryHasOperation, bool isHead, int parentCount) =>
        RewriteBlockedReason(repositoryHasOperation)
        ?? (parentCount > 1 ? "Merge commits cannot be rewritten."
            : isHead ? "Select an older commit. The list has all commits from it up to HEAD."
            : null);

    public const string FileHistoryComparisonHint =
        "File history in Browse files is available for one commit. Select one commit to open it.";

    public static string? FileHistoryAtCommitBlockedReason(bool isComparison, bool hasCommit) =>
        isComparison ? FileHistoryComparisonHint
        : !hasCommit ? "The selected commit is not available."
        : null;

    public static string? OpenSnapshotBlockedReason(RepositoryFileSnapshot? snapshot, bool repositoryAvailable = true)
    {
        if (!repositoryAvailable)
        {
            return "The repository is not available.";
        }

        if (snapshot is null)
        {
            return "Select a file first.";
        }

        if (snapshot.IsWorkingCopy)
        {
            return null;
        }

        if (snapshot.CommitSha.Length == 0)
        {
            return snapshot.Kind == TreeEntryKind.Tree ? "Select a file, not a folder." : "This file is not shown at one commit. Select one commit.";
        }

        return snapshot.Kind switch
        {
            TreeEntryKind.Tree => "Select a file, not a folder.",
            TreeEntryKind.Submodule => "Submodules are not opened as files.",
            TreeEntryKind.Symlink => "Symbolic links are not opened as files.",
            _ when snapshot.Oid.Length == 0 || snapshot.Path.Length == 0 => "This file does not exist at this commit.",
            _ => null,
        };
    }

    public static string? SaveAsBlockedReason(RepositoryFileSnapshot? snapshot, bool repositoryAvailable = true) =>
        OpenSnapshotBlockedReason(snapshot, repositoryAvailable);

    public static string? WorkingFileBlockedReason(WorkingFileCheck check, bool repositoryAvailable = true) =>
        !repositoryAvailable ? "The repository is not available."
        : check.IsSafe ? null
        : check.Reason ?? RepositoryPathSafety.MissingFileReason;

    public static string? OpenInEditorBlockedReason(
        RepositoryFileSnapshot? snapshot,
        string? headSha,
        WorkingFileCheck workingFile,
        bool repositoryAvailable = true)
    {
        if (!repositoryAvailable)
        {
            return "The repository is not available.";
        }

        if (snapshot is null)
        {
            return "Select a file first.";
        }

        if (!snapshot.IsWorkingCopy)
        {
            var snapshotBlocked = OpenSnapshotBlockedReason(snapshot, repositoryAvailable);
            if (snapshotBlocked is not null)
            {
                return snapshotBlocked;
            }

            if (snapshot.CommitSha.Length == 0)
            {
                return "Select a commit first.";
            }

            if (string.IsNullOrEmpty(headSha) || !string.Equals(snapshot.CommitSha, headSha, StringComparison.Ordinal))
            {
                return "Open in editor opens the working file at the current HEAD. This file is from another commit. Select the HEAD commit or use Changes.";
            }
        }

        return workingFile.IsSafe ? null : workingFile.Reason ?? RepositoryPathSafety.MissingFileReason;
    }

    public static string? CopyCommitShaBlockedReason(bool hasCommitSha, bool isComparison) =>
        isComparison ? "Copy SHA is available for one commit. Select one commit."
        : !hasCommitSha ? "No commit is selected."
        : null;
}
