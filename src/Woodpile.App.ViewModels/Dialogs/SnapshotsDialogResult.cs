using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Snapshot">The selected snapshot for a restore or a delete.</param>
public sealed record SnapshotsDialogResult(SnapshotActionKind Kind, WorktreeSnapshot? Snapshot = null);
