using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record DeleteWorktreeDialogRequest(
    string Name,
    string Path,
    int ChangesCount,
    string? BranchName,
    bool BranchMerged,
    string BaseBranch,
    bool IsLocked,
    string? DetachedBackup,
    bool FolderExists,
    IReadOnlyList<WorktreeSubmodule> Submodules,
    bool HasSubmoduleRemains,
    string? IgnoredExample);
