using Woodpile.Platform.Shell;

namespace Woodpile.Tests.Fixtures;

/// <summary>Deletes like the bin of the system, and keeps the text of each file. A test never uses the real bin.</summary>
public sealed class FakeBin : IPlatformShell
{
    /// <summary>The text by file name. A file in a deleted folder has the path from that folder.</summary>
    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Runs before a delete. It can throw.</summary>
    public Action<string>? BeforeDelete { get; set; }

    public List<string> OpenedFolders { get; } = [];

    public List<string> OpenedFiles { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    public List<(string? Command, string Path)> EditedFiles { get; } = [];

    public void OpenFolder(string path) => OpenedFolders.Add(path);

    public void OpenFile(string path) => OpenedFiles.Add(path);

    public void OpenUrl(string url) => OpenedUrls.Add(url);

    public void OpenInEditor(string? command, string path) => EditedFiles.Add((command, path));

    public void OpenTerminal(string path, string? command = null) { }

    public void AllowSetForegroundWindow(int processId) { }

    public void DeleteToRecycleBin(string path)
    {
        BeforeDelete?.Invoke(path);
        if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null)
        {
            var parent = Path.GetDirectoryName(path)!;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                Files[Path.GetRelativePath(parent, file).Replace('\\', '/')] = File.ReadAllText(file);
            }

            TestDirectory.Delete(path);
        }
        else if (File.Exists(path))
        {
            Files[Path.GetFileName(path)] = File.ReadAllText(path);
            File.Delete(path);
        }
    }
}
