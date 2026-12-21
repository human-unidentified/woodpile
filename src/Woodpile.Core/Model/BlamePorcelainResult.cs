namespace Woodpile.Core.Model;

public sealed record BlamePorcelainResult(
    IReadOnlyList<BlameEntry> Entries,
    IReadOnlyList<string> Lines);
