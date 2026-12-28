using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public sealed record StashItem(StashEntry Entry)
{
    public string RefName => Entry.RefName;

    public string Message => Entry.Message;

    public string Display => Entry.Display;

    public string Sha => Entry.Sha;

    public string ShortSha => ShaText.ShortSha(Entry.Sha);

    public DateTimeOffset CreatedAt => Entry.CreatedAt;

    public string Tooltip => SidebarHints.StashTooltip(this);

    public string AccessibleName => SidebarHints.StashAccessibleName(this);

    public override string ToString() => Display;
}
