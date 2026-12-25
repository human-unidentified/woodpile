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
        var quoteRemoved = false;
        // On Windows, "D:\my repo\" arrives as D:\my repo": the backslash escapes the closing quote.
        if (OperatingSystem.IsWindows() && path.EndsWith('"'))
        {
            path = path[..^1];
            quoteRemoved = true;
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // "C:\" arrives as C:", and "\\?\C:\" arrives as \\?\C:". Only the removed quote
            // makes it the drive root: a bare drive designator without a quote stays
            // drive-relative (resolved from the caller).
            var text = path;
            if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                text = text[4..];
            }

            if (quoteRemoved && text.Length == 2 && text[1] == ':' && char.IsLetter(text[0]))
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
        // An extended-length prefix is not path text: validate only the remainder after it
        // (\\?\C:\repo checks C:\repo, \\?\UNC\server\share checks the UNC remainder).
        var text = path;
        if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            text = text[4..];
            if (text.Length == 0)
            {
                return false;
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c < ' ' || c is '<' or '>' or '"' or '|' or '?' or '*')
            {
                return false;
            }

            if (c == ':' && !(i == 1 && char.IsLetter(text[0])))
            {
                return false;
            }
        }

        return true;
    }
}
