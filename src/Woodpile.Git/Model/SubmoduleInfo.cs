namespace Woodpile.Git.Model;

public sealed record SubmoduleInfo(
    string Path,
    string Sha,
    SubmoduleState State);
