namespace Woodpile.Git.Ops;

/// <summary>A path that an operation writes.</summary>
/// <param name="Status">The letter of git: "A" for a new file, "M" or "T" for a changed file.</param>
internal sealed record WrittenPath(string Path, bool IsSubmodule, char Status)
{
    /// <summary>git stops on a conflict when a commit changes a file that the current commit does not have.</summary>
    public bool CanConflict => Status != 'A';
}
