using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed record RewriteBackupAction(RewriteBackup Backup, bool Restore);
