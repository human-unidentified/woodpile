namespace Woodpile.App.ViewModels;

public static class DisabledActionRules
{
    public static string? DeleteBranchBlockedReason(bool isCurrentBranch) =>
        isCurrentBranch ? "Cannot delete the current branch. Switch to another branch first." : null;

    public static string? DiscardBlockedReason(bool anyFileStaged) =>
        anyFileStaged ? "Some files are staged. Unstage them before you discard." : null;

    public static string? RewriteBlockedReason(bool repositoryHasOperation) =>
        repositoryHasOperation ? "Finish or abort the current merge/rebase before rewriting history." : null;
}
