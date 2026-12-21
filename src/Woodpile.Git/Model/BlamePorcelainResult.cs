namespace Woodpile.Git.Model;

public sealed record BlamePorcelainResult(
    IReadOnlyList<BlameEntry> Entries,
    IReadOnlyList<string> Lines);
