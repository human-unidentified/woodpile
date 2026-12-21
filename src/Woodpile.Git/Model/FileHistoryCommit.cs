namespace Woodpile.Git.Model;

public sealed record FileHistoryCommit(
    Commit Commit,
    string Path,
    string? OldPath = null);
