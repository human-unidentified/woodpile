using Avalonia;

namespace Woodpile.App.ViewModels;

public sealed record BranchItem(
    string Name,
    bool IsCurrent,
    string? DisplayLabel = null,
    string? WorktreePath = null,
    string? WorktreeTooltip = null,
    string Sha = "",
    int Depth = 0,
    bool IsSelected = false)
{
    public string Label => (DisplayLabel ?? Name).TrimStart();

    public bool IsInWorktree => !string.IsNullOrEmpty(WorktreePath);

    public Thickness IndentMargin => new(Depth * 12, 0, 0, 0);
}
