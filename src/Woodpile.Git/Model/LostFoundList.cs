namespace Woodpile.Git.Model;

/// <param name="Commits">The newest lost commits, at most the limit of the reader.</param>
/// <param name="CommitCount">All lost commits that the reader found.</param>
/// <param name="Stashes">The newest lost stashes, at most the limit of the reader.</param>
/// <param name="StashCount">All lost stashes that the reader found.</param>
/// <param name="IsIncomplete">True when git reported problems during the search.</param>
public sealed record LostFoundList(
    IReadOnlyList<LostCommit> Commits,
    int CommitCount,
    IReadOnlyList<LostCommit> Stashes,
    int StashCount,
    bool IsIncomplete);
