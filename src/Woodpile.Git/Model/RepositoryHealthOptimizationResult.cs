namespace Woodpile.Git.Model;

public sealed record RepositoryHealthOptimizationResult(
    RepositoryHealth Health,
    long StatusBeforeMs,
    long StatusAfterMs,
    bool FsmonitorReverted,
    long FsmonitorBeforeMs,
    long FsmonitorAfterMs);
