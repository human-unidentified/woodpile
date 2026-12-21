namespace Woodpile.Git.Ops;

public sealed record MergeToolResult(int ExitCode, bool FileChanged, bool HasConflictMarkers)
{
    public bool CanMarkResolved => ExitCode == 0 && FileChanged && !HasConflictMarkers;
}
