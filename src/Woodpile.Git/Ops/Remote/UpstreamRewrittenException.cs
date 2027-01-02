using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

/// <summary>A merge or fast-forward pull stopped after its fetch, because the upstream was rewritten.</summary>
public sealed class UpstreamRewrittenException(UpstreamRewriteInfo rewrite, bool updateRefs)
    : Exception("The pull stopped, because the upstream was rewritten. Pull again.")
{
    public UpstreamRewriteInfo Rewrite { get; } = rewrite;

    /// <summary>"rebase.updateRefs" is on.</summary>
    public bool UpdateRefs { get; } = updateRefs;
}
