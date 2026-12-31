namespace Woodpile.Git.Model;

public sealed record DiffLine(
    DiffLineKind Kind,
    int? OldNo,
    int? NewNo,
    string Text,
    bool NoNewline = false,
    // A context line of a diff that ignores whitespace: `Text` is from the new file, this is the other old one.
    string? OldText = null);
