namespace Woodpile.Git.Ops;

/// <param name="Head">The commit of the current branch, or null in a branch with no commit.</param>
/// <param name="Heads">The fetched commits to merge or to rebase onto.</param>
internal sealed record FetchedPull(string? Head, IReadOnlyList<string> Heads, string? ForkPoint);
