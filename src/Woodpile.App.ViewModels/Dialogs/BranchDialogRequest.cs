namespace Woodpile.App.ViewModels.Dialogs;

public sealed record BranchDialogRequest(
    string? SelectedShortSha,
    string? SelectedSubject,
    string? StartBranch,
    string? StartLabelText,
    IReadOnlyList<string>? ExistingBranchNames,
    Func<string, CancellationToken, Task<bool>>? ValidateName = null);
