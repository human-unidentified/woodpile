namespace Woodpile.Git.Ops;

/// <param name="Reason">Why the branch was skipped or failed, or null.</param>
/// <param name="SubmoduleProblem">The branch moved, but its submodules did not. Null when all is well.</param>
public sealed record BranchUpdateResult(
    BranchUpdateStep Step,
    BranchUpdateOutcome Outcome,
    string? Reason = null,
    bool NeedsAttention = false,
    string? SubmoduleProblem = null);
