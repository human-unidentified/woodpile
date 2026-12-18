namespace Woodpile.Core.Model;

public sealed record RepositoryHealth(
    bool FsmonitorEnabled,
    bool UntrackedCacheEnabled,
    bool HasCommitGraph);
