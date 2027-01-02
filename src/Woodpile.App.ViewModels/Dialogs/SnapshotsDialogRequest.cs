using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Old">The snapshots that the limits in the settings remove.</param>
/// <param name="RestoreBlockedReason">Why no snapshot can be restored now, or null.</param>
/// <param name="Notice">The result of the last action, or null.</param>
public sealed record SnapshotsDialogRequest(
    IReadOnlyList<WorktreeSnapshot> Snapshots,
    IReadOnlyList<WorktreeSnapshot> Old,
    string? RestoreBlockedReason,
    string? Notice);
