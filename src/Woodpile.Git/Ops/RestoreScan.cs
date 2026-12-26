namespace Woodpile.Git.Ops;

/// <param name="Files">The files that are not in git and that the reset replaces. A stash keeps them first.</param>
/// <param name="Refusal">Why the restore must not start, or null.</param>
public sealed record RestoreScan(IReadOnlyList<string> Files, string? Refusal)
{
    /// <summary>The part of <see cref="Files"/> that git does not ignore.</summary>
    public IReadOnlyList<string> Untracked { get; init; } = [];

    public static RestoreScan Refused(string reason) => new([], reason);
}
