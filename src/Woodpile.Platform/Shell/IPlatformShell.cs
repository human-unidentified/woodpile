namespace Woodpile.Platform.Shell;

public interface IPlatformShell
{
    void OpenFolder(string path);

    void OpenFile(string path);

    void OpenUrl(string url);

    void OpenInEditor(string? command, string path);

    void OpenTerminal(string path, string? command = null);

    void DeleteToRecycleBin(string path);

    /// <summary>Lets the window of <paramref name="processId"/> come to the front. A no-op outside Windows.</summary>
    void AllowSetForegroundWindow(int processId);
}
