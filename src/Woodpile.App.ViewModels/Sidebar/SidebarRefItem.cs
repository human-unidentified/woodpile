namespace Woodpile.App.ViewModels;

public sealed record SidebarRefItem(
    string Label,
    string Sha,
    string Name = "",
    int Depth = 0,
    SidebarRefKind Kind = SidebarRefKind.RemoteBranch) : ITreeRow
{
    public string Key => "leaf:" + Name;

    public string Tooltip => SidebarHints.RefTooltip(Kind, Name, Sha);

    public string AccessibleName => SidebarHints.RefAccessibleName(Kind, Name, Sha);

    public override string ToString() => Name;
}
