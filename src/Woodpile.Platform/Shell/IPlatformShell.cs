namespace Woodpile.Platform.Shell;

public interface IPlatformShell
{
    void OpenFolder(string path);

    void OpenFile(string path);

    void OpenUrl(string url);

    void OpenInEditor(string? command, string path);

    void OpenTerminal(string path, string? command = null);

    void DeleteToRecycleBin(string path);
}
