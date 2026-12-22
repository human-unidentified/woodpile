namespace Woodpile.Git.Model;

/// <summary>
/// Details of a merge, rebase, cherry-pick or revert that is in progress.
/// <c>Source</c> is the merged branch, the rebased branch or the short commit id.
/// <c>Target</c> is the rebase base. <c>Step</c> and <c>TotalSteps</c> are 0 when the operation has no steps.
/// </summary>
public sealed record OperationInfo(string? Source, string? Target, int Step, int TotalSteps);
