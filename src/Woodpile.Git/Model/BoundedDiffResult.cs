namespace Woodpile.Git.Model;

public sealed record BoundedDiffResult(BoundedDiffStatus Status, IReadOnlyList<DiffFile> Files);
