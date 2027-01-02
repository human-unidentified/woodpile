namespace Woodpile.App.ViewModels;

/// <summary>Another worktree that has a branch checked out. Git refuses to check that branch out or delete it here.</summary>
public sealed record BranchWorktree(string Path, bool IsMissing);
