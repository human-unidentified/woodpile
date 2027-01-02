using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public static class PullMode
{
    /// <param name="repositoryBehavior">The setting of the repository. Fast-forward only is its default, so it counts as not set.</param>
    /// <param name="lastWasRebase">The last choice in the Pull dialog, in any repository.</param>
    /// <param name="configured">The mode of the git settings of the repository, or null.</param>
    public static PullStrategy For(PullBehavior repositoryBehavior, bool lastWasRebase, PullStrategy? configured = null)
    {
        if (repositoryBehavior == PullBehavior.Merge)
        {
            return PullStrategy.Merge;
        }

        return lastWasRebase || repositoryBehavior == PullBehavior.Rebase
            ? PullStrategy.Rebase
            : configured ?? PullStrategy.FastForwardOnly;
    }
}
