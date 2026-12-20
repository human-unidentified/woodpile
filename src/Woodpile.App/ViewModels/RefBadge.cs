namespace Woodpile.App.ViewModels;

public sealed record RefBadge(string Text, RefBadgeKind Kind, string? ToolTip = null)
{
    public bool IsHead => Kind == RefBadgeKind.Head;

    public bool IsLocal => Kind == RefBadgeKind.LocalBranch;

    public bool IsRemote => Kind == RefBadgeKind.RemoteBranch;

    public bool IsTag => Kind == RefBadgeKind.Tag;

    public bool IsWorktree => Kind == RefBadgeKind.Worktree;

    public bool IsOverflow => Kind == RefBadgeKind.Overflow;

    public string Tip => string.IsNullOrEmpty(ToolTip) ? Text : ToolTip;
}
