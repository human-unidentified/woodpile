namespace Woodpile.App.ViewModels.Dialogs;

public sealed record CheckoutRemoteDialogRequest(
    string RemoteBranchName,
    string InitialLocalBranch,
    IReadOnlyList<string> ExistingLocalBranches,
    Func<string, CancellationToken, Task<bool>>? ValidateName = null,
    IReadOnlyDictionary<string, BranchWorktree>? Worktrees = null);
