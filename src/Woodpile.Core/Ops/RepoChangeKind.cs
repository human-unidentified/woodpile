namespace Woodpile.Core.Ops;

[Flags]
public enum RepoChangeKind
{
    None = 0,
    Refs = 1,
    Status = 2,
    Worktrees = 4,
    Submodules = 8,
}
