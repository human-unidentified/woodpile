namespace Woodpile.App.ViewModels.Dialogs;

public sealed record WorktreeCreateDialogRequest(
    string MainPath,
    string? CurrentBranch,
    IReadOnlyList<string> LocalBranches,
    string? SelectedCommitSha,
    string? PreselectedBranch,
    string? PathTemplate,
    bool InitSubmodules,
    bool OpenInVsCode,
    string? EditorCommand,
    Func<string, CancellationToken, Task<bool>>? ValidateName = null);
