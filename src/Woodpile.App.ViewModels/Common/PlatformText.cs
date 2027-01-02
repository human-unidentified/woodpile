namespace Woodpile.App;

internal static class PlatformText
{
    public static string FileManager =>
        OperatingSystem.IsWindows() ? "Explorer" : OperatingSystem.IsMacOS() ? "Finder" : "Files";

    public static string OpenInFolder => $"Open in {FileManager}";

    public static string OpenInFolderMenuHeader => $"Open in _{FileManager}";

    public static string ShowInFolder => $"Show in {FileManager}";

    public static string OpenInEditor(string? command)
    {
        var name = EditorName(command);
        return name.Length == 0 ? "Open in editor" : $"Open in editor ({name})";
    }

    public static string OpeningInEditor(string? command)
    {
        var name = EditorName(command);
        return name.Length == 0 ? "Opening in editor" : $"Opening in editor ({name})";
    }

    public static string EditorName(string? command)
    {
        var token = FirstToken(command);
        if (token.Length == 0)
        {
            return string.Empty;
        }

        return Path.GetFileNameWithoutExtension(token.Replace('\\', '/')).Trim();
    }

    private static string FirstToken(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return string.Empty;
        }

        var text = command.Trim();
        if (text[0] is '"' or '\'')
        {
            var quote = text[0];
            var end = text.IndexOf(quote, 1);
            return end < 0 ? text[1..] : text[1..end];
        }

        var index = 0;
        while (index < text.Length && !char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return text[..index];
    }
}
