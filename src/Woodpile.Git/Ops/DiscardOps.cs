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

    public async Task DiscardAsync(
        IReadOnlyList<string> trackedPaths,
        IReadOnlyList<string> untrackedPaths,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (trackedPaths.Count > 0)
        {
            await new IndexOps(_session.Runner).RestoreWorktreeAsync(_session.RepoPath, trackedPaths, onOutput, cancellationToken: cancellationToken);
        }

        foreach (var path in untrackedPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = ToFullPath(path);
            if (path.EndsWith('/') || path.EndsWith('\\'))
            {
                var files = await _session.ReadUntrackedFilesAsync(path, cancellationToken);
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _shell.DeleteToRecycleBin(ToFullPath(file));
                }

                DeleteEmptyDirectories(fullPath);
            }
            else
            {
                _shell.DeleteToRecycleBin(fullPath);
            }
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
