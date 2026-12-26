namespace Woodpile.App.ViewModels;

public static class GitCheckTimeout
{
    public static string? ErrorFor(string? checkedPath, string acceptedPath, int seconds) =>
        string.Equals(checkedPath?.Trim() ?? string.Empty, acceptedPath, StringComparison.Ordinal)
            ? null
            : $"Git did not answer in {seconds} seconds. Check the git path.";
}
