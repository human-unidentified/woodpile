namespace Woodpile.App;

/// <summary>Reads the folder that the command line names. Helper starts never come here: CliMode ends them first.</summary>
internal static class StartupArguments
{
    public static string? ReadFolder(IReadOnlyList<string> args, string currentDirectory)
    {
        if (args is null || args.Count == 0)
        {
            return null;
        }

        var first = args[0];
        if (string.IsNullOrWhiteSpace(first) || first.StartsWith("--", StringComparison.Ordinal))
        {
            return null;
        }

        var path = first;
        // On Windows, "D:\my repo\" arrives as D:\my repo": the backslash escapes the closing quote.
        if (OperatingSystem.IsWindows() && path.EndsWith('"'))
        {
            path = path[..^1];
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // "C:\" arrives as C:". A bare drive designator is drive-relative, not the drive root.
            if (path.Length == 2 && path[1] == ':' && char.IsLetter(path[0]))
            {
                path += '\\';
            }

            if (!IsValidWindowsPathText(path))
            {
                return null;
            }
        }

        try
        {
            return Path.GetFullPath(path, currentDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // GetFullPath accepts some text that Windows cannot use in a path, so check the text itself.
    private static bool IsValidWindowsPathText(string path)
    {
        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (c < ' ' || c is '<' or '>' or '"' or '|' or '?' or '*')
            {
                return false;
            }

            if (c == ':' && !(i == 1 && char.IsLetter(path[0])))
            {
                return false;
            }
        }

        return true;
    }
}
