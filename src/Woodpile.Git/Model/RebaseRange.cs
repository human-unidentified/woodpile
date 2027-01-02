namespace Woodpile.Git.Model;

/// <param name="BaseSha">The parent of the oldest commit, or null when it is the root commit.</param>
/// <param name="Commits">The newest first.</param>
public sealed record RebaseRange(string? BaseSha, IReadOnlyList<RebaseCommit> Commits);
