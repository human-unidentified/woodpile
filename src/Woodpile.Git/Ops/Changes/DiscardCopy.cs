namespace Woodpile.Git.Ops;

/// <summary>A file in the git folder that a partial discard kept, because it did not finish.</summary>
/// <param name="RelativePath">Null when the folder of the file is not known.</param>
/// <param name="IsLink">The copy is a text file with the target of a symbolic link.</param>
public sealed record DiscardCopy(string CopyPath, string? RelativePath, bool IsLink, DateTimeOffset CreatedAt)
{
    public string Name => RelativePath ?? Path.GetFileName(CopyPath);
}
