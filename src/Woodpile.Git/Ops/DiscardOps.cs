using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

public sealed class DiscardOps
{
    private readonly RepoSession _session;
    private readonly IPlatformShell _shell;

    public DiscardOps(RepoSession session, IPlatformShell shell)
    {
        _session = session;
        _shell = shell;
    }

    /// <summary>
    /// Deletes exactly <paramref name="untrackedFiles"/>. A folder in <paramref name="untrackedFolders"/>
    /// is removed only when it is empty after that, so a file that appeared later stays.
    /// </summary>
    public async Task DiscardAsync(
        IReadOnlyList<string> trackedPaths,
        IReadOnlyList<string> untrackedFiles,
        IReadOnlyList<string> untrackedFolders,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (trackedPaths.Count > 0)
        {
            await new IndexOps(_session.Runner).RestoreWorktreeAsync(_session.RepoPath, trackedPaths, onOutput, cancellationToken: cancellationToken);
        }

        foreach (var file in untrackedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _shell.DeleteToRecycleBin(ToFullPath(file));
        }

        foreach (var folder in untrackedFolders)
        {
            DeleteEmptyDirectories(ToFullPath(folder));
        }
    }

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            _session.RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static void DeleteEmptyDirectories(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            DeleteEmptyDirectories(directory);
        }

        if (!Directory.EnumerateFileSystemEntries(path).Any())
        {
            Directory.Delete(path, recursive: false);
        }
    }
}
