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

    /// <summary>
    /// The modes and object ids of the file in HEAD and in the index. Another value means that the diff can be
    /// different. Null when git gave none, for example for an untracked file.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>The object id and mode at the new side of a commit or comparison. Null for a deletion.</summary>
    public string? OldOid { get; init; }

    public string? NewOid { get; init; }

    public string? OldMode { get; init; }

    public string? NewMode { get; init; }
}
