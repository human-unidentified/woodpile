namespace Woodpile.Git.Ops;

public enum ExternalDiffSource
{
    /// <summary>The index against the working file.</summary>
    Unstaged,

    /// <summary>HEAD against the index.</summary>
    Staged,

    /// <summary>Two revisions, for a commit or a comparison of two commits.</summary>
    Revisions,
}
