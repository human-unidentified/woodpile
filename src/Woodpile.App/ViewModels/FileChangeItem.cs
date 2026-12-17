namespace Woodpile.App.ViewModels;

public sealed record FileChangeItem(string Path, char Status, bool IsStaged)
{
    public string Label => $"{Status}  {Path}";
}
