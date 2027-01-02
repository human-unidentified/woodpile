namespace Woodpile.App.ViewModels;

/// <param name="IsSkipped">The app did not try to open it.</param>
public sealed record FailedRepositoryItem(string Path, bool IsSkipped = false)
{
    public string Display => IsSkipped ? $"Not opened: {Path}" : $"Could not open: {Path}";
}
