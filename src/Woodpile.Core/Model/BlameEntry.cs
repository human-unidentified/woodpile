namespace Woodpile.Core.Model;

/// <summary>A run of lines that one commit introduced. Line numbers start at 1, as in git.</summary>
public sealed record BlameEntry(
    BlameCommit Commit,
    int SourceLine,
    int FinalLine,
    int LineCount);
