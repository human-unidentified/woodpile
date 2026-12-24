namespace Woodpile.Git.Model;

/// <summary>A part of a text, as a UTF-16 start index and length.</summary>
public readonly record struct TextRange(int Start, int Length);
