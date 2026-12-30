namespace Woodpile.Git.Ops;

public enum BranchUpdateOutcome
{
    /// <summary>There was nothing to do: up to date, ahead or with no upstream.</summary>
    Unchanged,
    Updated,
    Rebased,
    Skipped,
    Failed,
}
