namespace Woodpile.Platform.Text;

public static class PathText
{
    private static StringComparison Comparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool Same(string? first, string? second)
    {
        if (first is null || second is null)
        {
            return first is null && second is null;
        }

        return string.Equals(Normalize(first), Normalize(second), Comparison);
    }

    private static string Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full) ?? string.Empty;
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // Keep the separator of a root such as C:\ or /.
            return trimmed.Length <= root.Length ? full : trimmed;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
