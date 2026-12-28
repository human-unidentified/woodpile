using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record RewriteBackupsDialogResult(
    RewriteBackupActionKind Kind,
    IReadOnlyList<RewriteBackup> Backups);
