namespace Woodpile.Git.Ops;

/// <param name="Files">The ignored files that the reset replaces. A stash keeps them first.</param>
/// <param name="Refusal">Why the restore must not start, or null.</param>
public sealed record RestoreScan(IReadOnlyList<string> Files, string? Refusal)
{
    public static RestoreScan Refused(string reason) => new([], reason);
}
