namespace Woodpile.Git.Model;

public sealed record DiffFile(
    string OldPath,
    string NewPath,
    bool IsBinary,
    bool IsNewFile,
    bool IsDeletedFile,
    bool IsRenamed,
    IReadOnlyList<DiffHunk> Hunks,
    bool HasDecodingErrors = false);
