using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed record RewriteBackupAction(RewriteBackupActionKind Kind, IReadOnlyList<RewriteBackup> Backups);
