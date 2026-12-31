namespace Woodpile.Git.Model;

/// <param name="UpstreamSha">The upstream commit that was checked.</param>
/// <param name="Ahead">The commits that only the current branch has.</param>
/// <param name="Behind">The commits that only the upstream has.</param>
/// <param name="Equivalent">The local commits whose patch the upstream has as another commit.</param>
/// <param name="Removed">The other local commits that "git pull --rebase" does not keep.</param>
public sealed record UpstreamRewriteInfo(string Upstream, string UpstreamSha, int Ahead, int Behind, int Equivalent, IReadOnlyList<Commit> Removed);
