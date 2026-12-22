namespace Woodpile.App.ViewModels;

public sealed record SidebarRefItem(
    string Label,
    string Sha,
    string Name = "",
    int Depth = 0) : ITreeRow
{
    public string Key => "leaf:" + Name;

    public override string ToString() => Name;
}
