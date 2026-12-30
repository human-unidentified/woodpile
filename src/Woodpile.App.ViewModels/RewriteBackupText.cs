using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class RewriteBackupText
{
    public static string KindText(RewriteBackup backup) => backup.Kind switch
    {
        BackupKind.Branch => "Branch deleted",
        BackupKind.Stash => "Stash dropped",
        BackupKind.Discard => "Discarded edits",
        _ => backup.Branch,
    };
}
