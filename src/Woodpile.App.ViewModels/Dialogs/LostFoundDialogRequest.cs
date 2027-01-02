using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Backups">Null when git could not read the backups.</param>
/// <param name="Snapshots">Null when git could not read the snapshots.</param>
/// <param name="RestoreBlockedReason">Why no files can be restored now, or null.</param>
/// <param name="ReadLostAsync">Searches the lost commits. It gives null after an error.</param>
public sealed record LostFoundDialogRequest(
    IReadOnlyList<RewriteBackup>? Backups,
    IReadOnlyList<string> LocalBranches,
    IReadOnlyList<WorktreeSnapshot>? Snapshots,
    string? RestoreBlockedReason,
    Func<CancellationToken, Task<LostFoundList?>> ReadLostAsync);
