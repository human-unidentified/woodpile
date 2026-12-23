using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

public sealed class DiscardOps
{
    private const string SubmoduleMode = "160000";

    private readonly RepoSession _session;
    private readonly IPlatformShell _shell;

    public DiscardOps(RepoSession session, IPlatformShell shell)
    {
        _session = session;
        _shell = shell;
    }

    /// <summary>
    /// Deletes exactly <paramref name="untrackedFiles"/>, then restores <paramref name="trackedPaths"/>. It destroys
    /// nothing else that git does not have: it throws before any change when the restore would need to.
    /// A folder in <paramref name="untrackedFolders"/> is removed only when it is empty after that, so a file that
    /// appeared later stays.
    /// </summary>
    /// <param name="intentToAdd">Files of <paramref name="untrackedFiles"/> that also leave the index.</param>
    public async Task DiscardAsync(
        IReadOnlyList<string> trackedPaths,
        IReadOnlyList<string> untrackedFiles,
        IReadOnlyList<string> untrackedFolders,
        IReadOnlyList<string>? intentToAdd = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (await ReadRestoreProblemAsync(trackedPaths, untrackedFiles, cancellationToken).ConfigureAwait(false) is { } inTheWay)
        {
            throw new InvalidOperationException(
                $"Nothing was discarded. Git does not have '{inTheWay}', and the discard would destroy it. Move it, then discard again.");
        }

        // Before the restore: it writes over a new file that is where a tracked folder was.
        foreach (var file in untrackedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _shell.DeleteToRecycleBin(ToFullPath(file));
        }

        if (intentToAdd is { Count: > 0 })
        {
            await _session.Runner.RunAsync(
                _session.RepoPath,
                ["rm", "--cached", "--quiet", "--pathspec-from-file=-", "--pathspec-file-nul"],
                new GitOptions { StandardInput = string.Concat(intentToAdd.Select(path => path + "\0")) },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }

        foreach (var folder in untrackedFolders)
        {
            DeleteEmptyDirectories(ToFullPath(folder));
        }

        if (trackedPaths.Count > 0)
        {
            await new IndexOps(_session.Runner)
                .RestoreWorktreeAsync(_session.RepoPath, trackedPaths, onOutput, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The first thing on disk that "git restore" of the paths destroys or writes through, and that is not in
    /// <paramref name="confirmed"/>: a file or a link where a parent folder must be, or the content of a folder
    /// where a file must be.
    /// </summary>
    private async Task<string?> ReadRestoreProblemAsync(
        IReadOnlyList<string> trackedPaths,
        IReadOnlyList<string> confirmed,
        CancellationToken cancellationToken)
    {
        var allowed = confirmed.ToHashSet(
            OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        HashSet<string>? submodules = null;
        foreach (var path in trackedPaths)
        {
            var segments = path.Split('/');
            for (var length = 1; length <= segments.Length; length++)
            {
                var part = string.Join('/', segments.Take(length));
                var full = ToFullPath(part);
                var isLink = new FileInfo(full).LinkTarget is not null;
                var isFolder = Directory.Exists(full);
                if (length < segments.Length)
                {
                    if (isFolder && !isLink)
                    {
                        continue;
                    }

                    if ((isLink || File.Exists(full)) && !allowed.Contains(part))
                    {
                        return part;
                    }

                    break;
                }

                if (!isFolder || allowed.Contains(part))
                {
                    continue;
                }

                // A submodule is a folder, and the restore leaves its content alone.
                submodules ??= await ReadSubmodulesAsync(cancellationToken).ConfigureAwait(false);
                if (submodules.Contains(path))
                {
                    continue;
                }

                if (isLink)
                {
                    return part;
                }

                if (FindFileNotIn(full, part, allowed) is { } file)
                {
                    return file;
                }
            }
        }

        return null;
    }

    private static string? FindFileNotIn(string folder, string relativePath, HashSet<string> allowed)
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            var path = $"{relativePath}/{entry.Name}";
            if (entry is DirectoryInfo directory && directory.LinkTarget is null)
            {
                if (FindFileNotIn(directory.FullName, path, allowed) is { } found)
                {
                    return found;
                }
            }
            else if (!allowed.Contains(path))
            {
                return path;
            }
        }

        return null;
    }

    private async Task<HashSet<string>> ReadSubmodulesAsync(CancellationToken cancellationToken)
    {
        var result = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["ls-files", "--stage", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<mode> <sha> <stage>" TAB "<path>" NUL
        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => entry.StartsWith(SubmoduleMode, StringComparison.Ordinal))
            .Select(entry => entry[(entry.IndexOf('\t') + 1)..])
            .ToHashSet(StringComparer.Ordinal);
    }

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            _session.RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static void DeleteEmptyDirectories(string path)
    {
        // A nested repository keeps its empty folders: git does not open it without them.
        if (!Directory.Exists(path)
            || new DirectoryInfo(path).LinkTarget is not null
            || Path.Exists(Path.Combine(path, ".git")))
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
