namespace Woodpile.Git.Model;

/// <param name="Staged">The staged files that were checked, or null when the check failed.</param>
/// <param name="UncheckedFiles">Files that the check did not read because it reached a limit.</param>
public sealed record CommitGuardReport(
    IReadOnlyList<CommitGuardFinding> Findings,
    string? Staged,
    int UncheckedFiles = 0)
{
    public static CommitGuardReport Failed { get; } = new([], null);

    public bool HasNothingToShow => Staged is not null && Findings.Count == 0 && UncheckedFiles == 0;
}
