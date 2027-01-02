namespace Woodpile.Git.Model;

/// <summary>The files that a merge of two commits would leave with a conflict.</summary>
public sealed record ConflictPreview(IReadOnlyList<string> Files)
{
    public bool HasConflicts => Files.Count > 0;
}
