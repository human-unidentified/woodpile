using Woodpile.Core.Model;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private sealed record WorktreeReadResult(
        WorktreeInfo Worktree,
        string Path,
        bool IsCurrent,
        bool PathExists,
        int ChangesCount,
        bool StatusRead,
        DateTimeOffset? Activity,
        bool ActivityRead,
        WorktreeMetadata Metadata);
}
