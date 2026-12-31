namespace Woodpile.Git.Model;

/// <param name="Upstream">The name of the upstream branch.</param>
/// <param name="UpstreamSha">The fetched upstream commit that was checked.</param>
/// <param name="Commits">The commits of the current branch whose changes the rebase loses.</param>
public sealed record RebaseLoss(string Upstream, string UpstreamSha, IReadOnlyList<Commit> Commits);
