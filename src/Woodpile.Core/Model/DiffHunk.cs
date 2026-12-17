namespace Woodpile.Core.Model;

public sealed record DiffHunk(
    string Header,
    IReadOnlyList<DiffLine> Lines);
