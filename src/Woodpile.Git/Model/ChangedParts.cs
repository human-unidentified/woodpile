namespace Woodpile.Git.Model;

/// <summary>The parts of an old and a new line that differ.</summary>
public sealed record ChangedParts(IReadOnlyList<TextRange> Old, IReadOnlyList<TextRange> New);
