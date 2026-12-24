namespace Woodpile.App.ViewModels;

internal static class RestorePathRule
{
    // A drive or a share that is not connected also has no folder. Its tab must not be lost.
    // Windows loses the root then. Linux and macOS keep "/", but the mount folder is usually gone.
    // Directory.Exists is also false for "access denied", so only "not found" counts.
    public static bool IsDeleted(string path, Func<string, FileAttributes> readAttributes, bool isWindows)
    {
        try
        {
            readAttributes(path);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return false;
        }

        var anchor = isWindows
            ? Path.GetPathRoot(path)
            : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
        if (string.IsNullOrEmpty(anchor))
        {
            return false;
        }

        try
        {
            return readAttributes(anchor).HasFlag(FileAttributes.Directory);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return false;
        }
    }

    private static bool IsUnreadable(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
