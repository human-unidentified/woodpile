namespace Woodpile.Git.Model;

/// <param name="Snapshot">Null when there was nothing new to save.</param>
/// <param name="State">What the working copy looked like. An equal value means that nothing changed since.</param>
public sealed record SnapshotResult(WorktreeSnapshot? Snapshot, IReadOnlyList<string> SkippedFiles, string State);
