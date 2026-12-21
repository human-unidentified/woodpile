using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed record RewriteBackupAction(RewriteBackup Backup, bool Restore);
