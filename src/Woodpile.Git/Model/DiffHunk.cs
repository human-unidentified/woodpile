namespace Woodpile.Git.Model;

public sealed record DiffHunk(
    string Header,
    IReadOnlyList<DiffLine> Lines);
