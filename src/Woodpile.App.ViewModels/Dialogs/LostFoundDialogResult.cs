using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <summary>The selected action. Only one value is set.</summary>
/// <param name="Lost">The lost commit or stash to restore.</param>
public sealed record LostFoundDialogResult(
    RewriteBackupsDialogResult? Backup = null,
    SnapshotsDialogResult? Snapshot = null,
    LostCommit? Lost = null);
