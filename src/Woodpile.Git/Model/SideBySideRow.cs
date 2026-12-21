namespace Woodpile.Git.Model;

public sealed record SideBySideRow(DiffLine? Left, DiffLine? Right);
