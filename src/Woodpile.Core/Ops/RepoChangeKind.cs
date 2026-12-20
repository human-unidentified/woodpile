namespace Woodpile.Core.Ops;

[Flags]
public enum RepoChangeKind
{
    None = 0,
    Refs = 1,
    Status = 2,
    History = 4,
    Diff = 8,
    Worktrees = 16,
    Submodules = 32,
}
