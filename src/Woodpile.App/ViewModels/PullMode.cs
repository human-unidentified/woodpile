using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public static class PullMode
{
    /// <param name="repositoryBehavior">The setting of the repository. Fast-forward only is its default, so it counts as not set.</param>
    /// <param name="lastWasRebase">The last choice in the Pull dialog, in any repository.</param>
    public static PullStrategy For(string? repositoryBehavior, bool lastWasRebase)
    {
        if (string.Equals(repositoryBehavior, "merge", StringComparison.OrdinalIgnoreCase))
        {
            return PullStrategy.Merge;
        }

        return lastWasRebase || string.Equals(repositoryBehavior, "rebase", StringComparison.OrdinalIgnoreCase)
            ? PullStrategy.Rebase
            : PullStrategy.FastForwardOnly;
    }
}
