namespace Woodpile.App.ViewModels;

public sealed record RefBadge(string Text, RefBadgeKind Kind)
{
    public bool IsHead => Kind == RefBadgeKind.Head;

    public bool IsLocal => Kind == RefBadgeKind.LocalBranch;

    public bool IsRemote => Kind == RefBadgeKind.RemoteBranch;

    public bool IsTag => Kind == RefBadgeKind.Tag;

    public bool IsWorktree => Kind == RefBadgeKind.Worktree;
}
