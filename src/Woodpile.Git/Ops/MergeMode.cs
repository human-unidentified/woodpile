namespace Woodpile.Git.Ops;

public enum MergeMode
{
    /// <summary>Fast-forward when git can, otherwise create a merge commit.</summary>
    Default,

    /// <summary>Always create a merge commit (<c>--no-ff</c>).</summary>
    NoFastForward,

    /// <summary>Stage the changes and leave the commit to the user (<c>--squash</c>).</summary>
    Squash,
}
