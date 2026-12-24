namespace Woodpile.Git.Ops;

/// <param name="Files">
/// What a hard reset destroys and git has no copy of: untracked and ignored files, and whole folders with "/" at the end.
/// </param>
/// <param name="Refusal">Why the reset must not start, or null.</param>
/// <param name="MayKeepSome">True when Woodpile could not check which files are outside the sparse checkout. git keeps those.</param>
public sealed record ResetScan(IReadOnlyList<string> Files, string? Refusal, bool MayKeepSome = false);
