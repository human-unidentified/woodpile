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

    public static string Description(RewriteBackup backup)
    {
        switch (backup.Kind)
        {
            // The deleted branch is named here, because the second column says what happened to it.
            case BackupKind.Branch:
                return $"{backup.Branch}: {backup.Subject}";
            // The stored subject ends with a stamp that repeats the date column.
            case BackupKind.Discard:
                var stamp = backup.Subject.LastIndexOf(", woodpile discard backup ", StringComparison.Ordinal);
                return stamp < 0 ? backup.Subject : backup.Subject[..stamp];
            default:
                return backup.Subject;
        }
    }
}
