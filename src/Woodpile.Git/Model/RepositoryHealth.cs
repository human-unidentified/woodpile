namespace Woodpile.Git.Model;

public sealed record RepositoryHealth(
    bool FsmonitorEnabled,
    bool UntrackedCacheEnabled,
    bool HasCommitGraph,
    bool HasChangedPathFilters,
    bool HasChangedPathFiltersKnown = true);
