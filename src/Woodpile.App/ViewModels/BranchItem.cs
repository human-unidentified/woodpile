namespace Woodpile.App.ViewModels;

public sealed record BranchItem(string Name, bool IsCurrent, string? DisplayLabel = null)
{
    public string Label => DisplayLabel ?? (IsCurrent ? $"✓  {Name}" : $"    {Name}");
}
