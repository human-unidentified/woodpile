namespace Woodpile.Git.Model;

public sealed record RepoStatus(
    string? Branch,
    string? Upstream,
    int Ahead,
    int Behind,
    IReadOnlyList<FileChange> Changes,
    RepoState State,
    OperationInfo? Operation = null)
{
    public bool HasNoCommits { get; init; }

    public OperationIdentity OperationIdentity { get; init; } = new(State, string.Empty);
}
