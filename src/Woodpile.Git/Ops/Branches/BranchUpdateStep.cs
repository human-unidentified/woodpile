namespace Woodpile.Git.Ops;

/// <param name="Upstream">The short name of the upstream, or empty.</param>
/// <param name="NewSha">The commit of the upstream, or empty.</param>
/// <param name="OwnCommits">The local commits that the upstream does not have, for a diverged branch.</param>
/// <param name="IsCurrent">True for the branch that is checked out in the folder of the command.</param>
/// <param name="Skip">Why the branch cannot move, or null.</param>
public sealed record BranchUpdateStep(
    string Branch,
    string Upstream,
    string OldSha,
    string NewSha,
    BranchUpdateKind Kind,
    int OwnCommits = 0,
    bool IsCurrent = false,
    BranchUpdateSkip? Skip = null)
{
    public bool Moves => Skip is null && Kind is (BranchUpdateKind.FastForward or BranchUpdateKind.UpstreamRebased);

    /// <summary>Equal patches do not prove equal files, so the user must confirm such a move.</summary>
    public bool NeedsConfirmation => Moves && Kind == BranchUpdateKind.UpstreamRebased;
}
