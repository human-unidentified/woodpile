using Avalonia;

namespace Woodpile.App.ViewModels;

public sealed record SidebarRefItem(
    string Label,
    string Sha,
    string Name = "",
    int Depth = 0,
    string FullPath = "",
    bool IsExpanded = true)
{
    public bool IsGroup => string.IsNullOrEmpty(Name);

    public Thickness IndentMargin => new(Depth * 12, 0, 0, 0);
}
