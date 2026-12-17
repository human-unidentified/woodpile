namespace Woodpile.App.ViewModels;

public sealed record BranchItem(string Name, bool IsCurrent)
{
    public string Label => IsCurrent ? $"✓  {Name}" : $"    {Name}";
}
