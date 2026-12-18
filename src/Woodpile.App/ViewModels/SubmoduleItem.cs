using Woodpile.Core.Model;

namespace Woodpile.App.ViewModels;

public sealed record SubmoduleItem(
    string Path,
    string Sha,
    SubmoduleState State)
{
    public string ShortSha => Sha.Length > 7 ? Sha[..7] : Sha;

    public bool IsClean => State == SubmoduleState.Ok;

    public bool IsUninitialized => State == SubmoduleState.Uninitialized;
}
