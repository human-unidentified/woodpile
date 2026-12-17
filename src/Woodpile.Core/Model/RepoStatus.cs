namespace Woodpile.Core.Model;

public sealed record RepoStatus(
    string? Branch,
    string? Upstream,
    int Ahead,
    int Behind,
    IReadOnlyList<FileChange> Changes,
    RepoState State);
