using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record RestoreBranchDialogRequest(
    LostCommit Commit,
    string Name,
    IReadOnlyList<string> ExistingBranchNames,
    Func<string, CancellationToken, Task<bool>> ValidateName);
