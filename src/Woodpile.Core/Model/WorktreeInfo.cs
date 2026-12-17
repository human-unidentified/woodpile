namespace Woodpile.Core.Model;

public sealed record WorktreeInfo(
    string Path,
    string HeadSha,
    string? Branch,
    bool IsMain,
    bool IsLocked,
    bool IsPrunable);
