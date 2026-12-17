namespace Woodpile.Core.Model;

public sealed record SubmoduleInfo(
    string Path,
    string Sha,
    SubmoduleState State);
