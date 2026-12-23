using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

public sealed class DiscardOps
{
    private const string SubmoduleMode = "160000";

    private readonly record struct Entry(bool IsSubmodule, bool Conflicted, bool HasOurs);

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
        var index = await ReadIndexAsync(cancellationToken).ConfigureAwait(false);
        ThrowIfRestoreCannotWork(trackedPaths, untrackedFiles, index, index);
        if (trackedPaths.Count > 0 || intentToAdd is { Count: > 0 })
        {
            ThrowIfIndexIsLocked();
        }

        // Before the restore: it writes over a new file that is where a tracked folder was.
        MoveToBin(untrackedFiles, cancellationToken);
        await RemoveFromIndexAsync(intentToAdd ?? [], onOutput, cancellationToken).ConfigureAwait(false);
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
    /// The files of <paramref name="paths"/> that are on disk and not in HEAD. <see cref="DiscardAllAsync"/> moves
    /// them to the bin.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReadNewFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        // Without a commit the restore cannot work, so nothing goes to the bin.
        if (!await HasHeadAsync(cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var head = await ReadHeadAsync(cancellationToken).ConfigureAwait(false);
        return paths
            .Where(path => !head.ContainsKey(path) && IsFileOrLink(ToFullPath(path)))
            .ToList();
    }

    /// <summary>
    /// Brings the index and the worktree of <paramref name="paths"/> back to HEAD. The confirmed
    /// <paramref name="newFiles"/> go to the bin first. It destroys nothing else that HEAD and the index do not have:
    /// it throws before any change when the restore would need to, or cannot work.
    /// </summary>
    public async Task DiscardAllAsync(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> newFiles,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var restore = new IndexOps(_session.Runner);
        if (!await HasHeadAsync(cancellationToken).ConfigureAwait(false))
        {
            // git refuses and says why.
            await restore.RestoreIndexAndWorktreeAsync(_session.RepoPath, paths, onOutput, cancellationToken).ConfigureAwait(false);
            return;
        }

        var head = await ReadHeadAsync(cancellationToken).ConfigureAwait(false);
        var index = await ReadIndexAsync(cancellationToken).ConfigureAwait(false);
        // git restore refuses a conflict that has no version of the current branch.
        if (paths.FirstOrDefault(path => index.TryGetValue(path, out var entry) && entry is { Conflicted: true, HasOurs: false }) is { } conflicted)
        {
            throw new InvalidOperationException($"Nothing was discarded. '{conflicted}' is in conflict. Resolve the conflicts first.");
        }

        ThrowIfRestoreCannotWork(paths, newFiles, head, index);
        ThrowIfIndexIsLocked();

        MoveToBin(newFiles, cancellationToken);
        // git restore fails for a path that only the index has when HEAD has a file or a folder in its place.
        await RemoveFromIndexAsync(
            paths.Where(path => index.ContainsKey(path) && !head.ContainsKey(path)).ToList(),
            onOutput,
            cancellationToken).ConfigureAwait(false);
        foreach (var file in newFiles)
        {
            DeleteEmptyParents(file);
        }

        await restore.RestoreIndexAndWorktreeAsync(
            _session.RepoPath, paths.Where(head.ContainsKey).ToList(), onOutput, cancellationToken).ConfigureAwait(false);
    }

    private void ThrowIfRestoreCannotWork(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> confirmed,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index)
    {
        if (ReadRestoreProblem(paths, confirmed, source, index) is { } inTheWay)
        {
            throw new InvalidOperationException(
                $"Nothing was discarded. Git does not have '{inTheWay}', and the discard would destroy it. Move it, then discard again.");
        }
    }

    private void ThrowIfIndexIsLocked()
    {
        if (File.Exists(Path.Combine(_session.GitDir, "index.lock")))
        {
            throw new InvalidOperationException(
                "Nothing was discarded. Another git process is running, or it left the file index.lock in the git folder.");
        }
    }

    private void MoveToBin(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _shell.DeleteToRecycleBin(ToFullPath(file));
        }
    }

    private async Task RemoveFromIndexAsync(IReadOnlyList<string> paths, Action<string>? onOutput, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return;
        }

        // --force: it also removes an entry that differs from HEAD and from the file. --cached keeps the disk.
        await _session.Runner.RunAsync(
            _session.RepoPath,
            ["rm", "--cached", "--force", "--quiet", "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = string.Concat(paths.Select(path => path + "\0")) },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <summary>
    /// The first thing on disk that "git restore" of the paths destroys or writes through, and that is not in
    /// <paramref name="confirmed"/>: a file or a link where a parent folder must be, the content of a folder where a
    /// file must be, or a file that <paramref name="source"/> or <paramref name="index"/> does not have.
    /// </summary>
    private string? ReadRestoreProblem(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> confirmed,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index)
    {
        var allowed = confirmed.ToHashSet(
            OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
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

                if (allowed.Contains(part))
                {
                    continue;
                }

                // A submodule is a folder, and the restore leaves its content alone.
                if (isFolder && (source.TryGetValue(path, out var entry) || index.TryGetValue(path, out entry)) && entry.IsSubmodule)
                {
                    continue;
                }

                if (isFolder && !isLink)
                {
                    if (FindFileNotIn(full, part, allowed) is { } file)
                    {
                        return file;
                    }
                }
                else if ((isLink || File.Exists(full)) && !(source.ContainsKey(path) && index.ContainsKey(path)))
                {
                    return part;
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

    private async Task<bool> HasHeadAsync(CancellationToken cancellationToken)
    {
        var result = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["rev-parse", "--verify", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    // "<mode> <type> <sha>" TAB "<path>" NUL
    private Task<Dictionary<string, Entry>> ReadHeadAsync(CancellationToken cancellationToken) =>
        ReadEntriesAsync(["ls-tree", "-r", "-z", "--full-tree", "HEAD"], isIndex: false, cancellationToken);

    // "<mode> <sha> <stage>" TAB "<path>" NUL
    private Task<Dictionary<string, Entry>> ReadIndexAsync(CancellationToken cancellationToken) =>
        ReadEntriesAsync(["ls-files", "--stage", "-z"], isIndex: true, cancellationToken);

    private async Task<Dictionary<string, Entry>> ReadEntriesAsync(string[] command, bool isIndex, CancellationToken cancellationToken)
    {
        var result = await _session.Runner.RunAsync(
            _session.RepoPath,
            command,
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var line in result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t');
            var path = line[(tab + 1)..];
            var stage = isIndex ? line[tab - 1] : '0';
            var previous = entries.GetValueOrDefault(path);
            entries[path] = new Entry(
                line.StartsWith(SubmoduleMode, StringComparison.Ordinal),
                stage != '0',
                previous.HasOurs || stage == '2');
        }

        return entries;
    }

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            _session.RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static bool IsFileOrLink(string path) => File.Exists(path) || new FileInfo(path).LinkTarget is not null;

    // git tracks no folders. A folder that only held new files goes with them, as after a restore.
    private void DeleteEmptyParents(string file)
    {
        for (var slash = file.LastIndexOf('/'); slash > 0; slash = file.LastIndexOf('/', slash - 1))
        {
            var folder = ToFullPath(file[..slash]);
            if (!Directory.Exists(folder)
                || new DirectoryInfo(folder).LinkTarget is not null
                || Directory.EnumerateFileSystemEntries(folder).Any())
            {
                return;
            }

            Directory.Delete(folder, recursive: false);
        }
    }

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
