namespace Woodpile.Git.Ops;

/// <summary>Where a local branch is, compared with its upstream.</summary>
public enum BranchUpdateKind
{
    UpToDate,
    NoUpstream,
    UpstreamGone,
    Ahead,
    FastForward,

    /// <summary>Not a fast-forward, but the upstream has a copy of every local commit.</summary>
    UpstreamRebased,
    Diverged,
}
