namespace Woodpile.App.Views;

public sealed record WorktreeCreateDialogResult(
    string BranchName,
    bool ExistingBranch,
    string? BasePoint,
    string Agent,
    string Task,
    bool InitializeSubmodules,
    bool OpenInVsCode);
