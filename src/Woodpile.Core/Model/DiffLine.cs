namespace Woodpile.Core.Model;

public sealed record DiffLine(
    DiffLineKind Kind,
    int? OldNo,
    int? NewNo,
    string Text,
    bool NoNewline = false);
