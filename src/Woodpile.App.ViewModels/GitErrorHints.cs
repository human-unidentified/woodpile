namespace Woodpile.App.ViewModels;

/// <summary>Hints that explain a git error. Woodpile only explains; it does not change the git config.</summary>
internal static class GitErrorHints
{
    private const string LongPathHint =
        "Windows limits a path to 260 characters. To allow longer paths in this repository, run: git config core.longpaths true";

    /// <summary>The hint for the error, or null when no hint applies. Git writes English here (LC_ALL=C).</summary>
    public static string? For(string error, bool isWindows)
    {
        if (!isWindows || string.IsNullOrWhiteSpace(error))
        {
            return null;
        }

        return error.Contains("Filename too long", StringComparison.OrdinalIgnoreCase)
            ? LongPathHint
            : null;
    }
}
