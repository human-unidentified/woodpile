using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

/// <summary>A pull with rebase stopped after its fetch, before it changed the branch.</summary>
public sealed class RebaseLossException(RebaseLoss loss)
    : Exception("The pull stopped, because the rebase would remove commits. Pull again.")
{
    public RebaseLoss Loss { get; } = loss;
}
