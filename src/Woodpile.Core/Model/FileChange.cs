namespace Woodpile.Core.Model;

public sealed record FileChange(
    string Path,
    string? OldPath,
    FileChangeStatus Status,
    bool IsStaged);
