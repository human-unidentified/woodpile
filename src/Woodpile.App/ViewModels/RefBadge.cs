using Avalonia;
using Avalonia.Media;

namespace Woodpile.App.ViewModels;

public sealed record RefBadge(string Text, RefBadgeKind Kind)
{
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#2563EB"));
    private static readonly IBrush LocalBrush = new SolidColorBrush(Color.Parse("#3B82F6"));
    private static readonly IBrush RemoteBrush = new SolidColorBrush(Color.Parse("#6B7280"));
    private static readonly IBrush TagBrush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush WorktreeBrush = new SolidColorBrush(Color.Parse("#8B5CF6"));
    private static readonly IBrush TransparentBrush = Brushes.Transparent;
    private static readonly IBrush WhiteBrush = Brushes.White;

    public IBrush Background => Kind == RefBadgeKind.Head
        ? AccentBrush
        : Kind == RefBadgeKind.Worktree ? WorktreeBrush : TransparentBrush;

    public IBrush Foreground => Kind switch
    {
        RefBadgeKind.Head => WhiteBrush,
        RefBadgeKind.LocalBranch => LocalBrush,
        RefBadgeKind.RemoteBranch => RemoteBrush,
        RefBadgeKind.Tag => TagBrush,
        RefBadgeKind.Worktree => WhiteBrush,
        _ => TagBrush,
    };

    public IBrush BorderBrush => Kind switch
    {
        RefBadgeKind.Head => TransparentBrush,
        RefBadgeKind.LocalBranch => LocalBrush,
        RefBadgeKind.RemoteBranch => RemoteBrush,
        RefBadgeKind.Tag => TagBrush,
        RefBadgeKind.Worktree => TransparentBrush,
        _ => TagBrush,
    };

    public Thickness BorderThickness => Kind is RefBadgeKind.Head or RefBadgeKind.Worktree
        ? new Thickness(0)
        : new Thickness(1);
}
