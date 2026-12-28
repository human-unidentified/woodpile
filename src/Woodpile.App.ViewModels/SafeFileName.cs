using System.Text;

namespace Woodpile.App.ViewModels;

/// <summary>Builds a file name that the operating system accepts from a repository path.</summary>
public static class SafeFileName
{
    public const int MaxLength = 80;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string FromGitPath(string gitPath)
    {
        var slash = gitPath.LastIndexOf('/');
        return Sanitize(slash >= 0 ? gitPath[(slash + 1)..] : gitPath);
    }

    public static string Sanitize(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "file";
        }

        var builder = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            builder.Append(IsInvalid(character) ? '_' : character);
        }

        var result = TrimDotsAndSpaces(builder.ToString());
        if (result.Length == 0)
        {
            result = "file";
        }

        if (IsReserved(result))
        {
            result = "_" + result;
        }

        if (result.Length > MaxLength)
        {
            result = TruncateKeepingExtension(result, MaxLength);
            result = TrimDotsAndSpaces(result);
            if (result.Length == 0)
            {
                result = "file";
            }

            if (IsReserved(result))
            {
                result = "_" + result;
            }
        }

        return result;
    }

    public static bool IsInvalid(char character) =>
        character < 32
        || character is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*'
        || Path.GetInvalidFileNameChars().Contains(character);

    private static bool IsReserved(string name)
    {
        var dot = name.IndexOf('.');
        var stem = dot >= 0 ? name[..dot] : name;
        return ReservedNames.Contains(stem.TrimEnd(' '));
    }

    private static string TrimDotsAndSpaces(string value) => value.Trim().TrimEnd(' ', '.');

    private static string TruncateKeepingExtension(string name, int maxLength)
    {
        var dot = name.LastIndexOf('.');
        if (dot > 0)
        {
            var extension = name[dot..];
            var stem = name[..dot];
            if (extension.Length < maxLength)
            {
                var keep = maxLength - extension.Length;
                return stem[..Math.Min(stem.Length, keep)] + extension;
            }
        }

        return name[..maxLength];
    }
}
