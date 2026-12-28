using Woodpile.Platform.Shell;

namespace Woodpile.Tests.App.Fakes;

/// <summary>Records what the file actions ask the shell to do.</summary>
internal sealed class RecordingShell : IPlatformShell
{
    public List<string> OpenedFolders { get; } = [];

    public List<string> OpenedFiles { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    public List<(string? Command, string Path)> EditedFiles { get; } = [];

    public List<string> DeletedPaths { get; } = [];

    public Exception? OpenFileError { get; set; }

    public void OpenFolder(string path) => OpenedFolders.Add(path);

    public void OpenFile(string path)
    {
        if (OpenFileError is not null)
        {
            throw OpenFileError;
        }

        OpenedFiles.Add(path);
    }

    public void OpenUrl(string url) => OpenedUrls.Add(url);

    public void OpenInEditor(string? command, string path) => EditedFiles.Add((command, path));

    public void OpenTerminal(string path, string? command = null)
    {
    }

    public void DeleteToRecycleBin(string path) => DeletedPaths.Add(path);

    public void AllowSetForegroundWindow(int processId)
    {
    }
}
