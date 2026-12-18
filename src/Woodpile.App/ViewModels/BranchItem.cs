namespace Woodpile.App.ViewModels;

public sealed record BranchItem(
    string Name,
    bool IsCurrent,
    string? DisplayLabel = null,
    string? WorktreePath = null,
    string? WorktreeTooltip = null,
    string Sha = "")
{
    public string Label => DisplayLabel ?? (IsCurrent ? $"✓  {Name}" : $"    {Name}");

    public bool IsInWorktree => !string.IsNullOrEmpty(WorktreePath);
}
