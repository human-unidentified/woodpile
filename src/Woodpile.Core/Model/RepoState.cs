namespace Woodpile.Core.Model;

public enum RepoState
{
    Clean,
    Merging,
    Rebasing,
    CherryPicking,
    Reverting,
    Bisecting,
}
