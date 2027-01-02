namespace Woodpile.Git.Model;

/// <param name="Safety">The content of the files before the restore.</param>
public sealed record SnapshotRestoreResult(int FileCount, WorktreeSnapshot Safety);
