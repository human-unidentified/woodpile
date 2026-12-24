namespace Woodpile.Git.Model;

/// <summary>Tells one merge, rebase, cherry-pick or revert from another one of the same kind.</summary>
/// <param name="Key">The commit ids and the step of the operation. Empty when there is none.</param>
public sealed record OperationIdentity(RepoState State, string Key);
