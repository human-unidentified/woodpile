namespace Woodpile.Git.Model;

public enum RepoState
{
    Clean,
    Merging,
    Rebasing,
    ApplyingPatches,
    CherryPicking,
    Reverting,
    Bisecting,
}
