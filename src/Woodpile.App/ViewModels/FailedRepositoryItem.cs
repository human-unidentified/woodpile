namespace Woodpile.App.ViewModels;

public sealed record FailedRepositoryItem(string Path)
{
    public string Display => $"Could not open: {Path}";
}
