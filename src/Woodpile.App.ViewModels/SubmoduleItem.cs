using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public sealed record SubmoduleItem(
    string Path,
    string Sha,
    SubmoduleState State)
{
    public string ShortSha => ShaText.ShortSha(Sha);

    public bool IsClean => State == SubmoduleState.Ok;

    public bool IsUninitialized => State == SubmoduleState.Uninitialized;

    public string Tooltip => SidebarHints.SubmoduleTooltip(this);

    public string AccessibleName => SidebarHints.SubmoduleAccessibleName(this);
}
