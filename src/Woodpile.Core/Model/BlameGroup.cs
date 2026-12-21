namespace Woodpile.Core.Model;

/// <summary>A run of neighbour lines from one commit. <see cref="CommitIndex"/> is -1 while git has no answer.</summary>
public readonly record struct BlameGroup(int StartLine, int LineCount, int CommitIndex)
{
    public int EndLine => StartLine + LineCount;

    public bool IsPending => CommitIndex < 0;
}
