using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record RewriteBackupsDialogRequest(
    IReadOnlyList<RewriteBackup> Backups,
    IReadOnlyList<string> LocalBranches,
    string? OperationReason,
    Func<Task<string?>> ReadOperationReason);
