namespace Woodpile.Git.Model;

public sealed record FileChange(
    string Path,
    string? OldPath,
    FileChangeStatus Status,
    bool IsStaged)
{
    /// <summary>The old path of an unstaged rename ("git add -N"). <see cref="OldPath"/> is for staged changes.</summary>
    public string? MovedFrom { get; init; }

    public bool IsSubmodule { get; init; }
}
