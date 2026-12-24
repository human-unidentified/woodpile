namespace Woodpile.Git.Model;

/// <summary>A submodule with its own git folder in a linked worktree. The folder goes away with the worktree.</summary>
/// <param name="CommitsOnNoRemoteBranch">Commits of its branches, tags and HEAD that no remote branch has. Null when git cannot say.</param>
public sealed record WorktreeSubmodule(string Path, int? CommitsOnNoRemoteBranch, int Stashes);
