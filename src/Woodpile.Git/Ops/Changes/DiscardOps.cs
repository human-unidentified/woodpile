using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

public sealed class DiscardOps
{
    private const string SubmoduleMode = "160000";

    private const string SymlinkMode = "120000";

    private readonly record struct Entry(bool IsSubmodule, bool IsSymlink, bool Conflicted, bool HasOurs);

    private readonly RepoSession _session;
    private readonly IPlatformShell _shell;
    private readonly RewriteOps _backups;

    public DiscardOps(RepoSession session, IPlatformShell shell, RewriteOps? backups = null)
    {
        _session = session;
        _shell = shell;
        _backups = backups ?? new RewriteOps(session.Runner);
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
        IReadOnlyDictionary<string, FileStamp?>? shown = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfWindowsReadsAnotherName([.. untrackedFiles, .. untrackedFolders]);
        ThrowIfFilesChanged(shown);
        var index = await ReadIndexAsync(cancellationToken).ConfigureAwait(false);
        var checkedLinks = new HashSet<string>(StringComparer.Ordinal);
        await ThrowIfRestoreCannotWorkAsync(trackedPaths, untrackedFiles, index, index, checkedLinks, cancellationToken).ConfigureAwait(false);
        if (trackedPaths.Count > 0 || intentToAdd is { Count: > 0 })
        {
            ThrowIfIndexIsLocked();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var backup = await CreateBackupAsync(trackedPaths, cancellationToken).ConfigureAwait(false);
        try
        {
            await ChangeAsync(untrackedFiles, trackedPaths, async steps =>
            {
                await RemoveFromIndexAsync(intentToAdd ?? [], onOutput, steps).ConfigureAwait(false);
                foreach (var folder in untrackedFolders)
                {
                    DeleteEmptyDirectories(ToFullPath(folder));
                }

                var unchanged = await SkipChangedAsync(trackedPaths, shown, index, index, checkedLinks, steps).ConfigureAwait(false);
                steps.RestoreStarts();
                await new IndexOps(_session.Runner)
                    .RestoreWorktreeAsync(_session.RepoPath, unchanged, onOutput, CancellationToken.None)
                    .ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await DeleteBackupQuietlyAsync(backup).ConfigureAwait(false);
            throw;
        }
        catch (DiscardException exception) when (exception.Message.StartsWith("Nothing was discarded.", StringComparison.Ordinal))
        {
            await DeleteBackupQuietlyAsync(backup).ConfigureAwait(false);
            throw;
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
        IReadOnlyDictionary<string, FileStamp?>? shown = null,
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

        ThrowIfWindowsReadsAnotherName(newFiles);
        ThrowIfFilesChanged(shown);
        var checkedLinks = new HashSet<string>(StringComparer.Ordinal);
        await ThrowIfRestoreCannotWorkAsync(paths, newFiles, head, index, checkedLinks, cancellationToken).ConfigureAwait(false);
        ThrowIfIndexIsLocked();

        var tracked = paths.Where(head.ContainsKey).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        var backup = await CreateBackupAsync(tracked, cancellationToken).ConfigureAwait(false);
        try
        {
            await ChangeAsync(newFiles, tracked, async steps =>
            {
                // git restore fails for a path that only the index has when HEAD has a file or a folder in its place.
                await RemoveFromIndexAsync(
                    paths.Where(path => index.ContainsKey(path) && !head.ContainsKey(path)).ToList(), onOutput, steps).ConfigureAwait(false);
                foreach (var file in newFiles)
                {
                    DeleteEmptyParents(file);
                }

                var unchanged = await SkipChangedAsync(tracked, shown, head, index, checkedLinks, steps).ConfigureAwait(false);
                steps.RestoreStarts();
                await restore.RestoreIndexAndWorktreeAsync(_session.RepoPath, unchanged, onOutput, CancellationToken.None).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await DeleteBackupQuietlyAsync(backup).ConfigureAwait(false);
            throw;
        }
        catch (DiscardException exception) when (exception.Message.StartsWith("Nothing was discarded.", StringComparison.Ordinal))
        {
            await DeleteBackupQuietlyAsync(backup).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<RewriteBackup?> CreateBackupAsync(IReadOnlyList<string> trackedPaths, CancellationToken cancellationToken)
    {
        if (trackedPaths.Count == 0)
        {
            return null;
        }

        try
        {
            return await _backups.CreateDiscardBackupAsync(_session.RepoPath, trackedPaths, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DiscardException(
                $"Nothing was discarded. The edits could not be backed up first.\n{DiscardSteps.Reason(exception)}",
                exception);
        }
    }

    private async Task DeleteBackupQuietlyAsync(RewriteBackup? backup)
    {
        if (backup is null)
        {
            return;
        }

        try
        {
            await _backups.DeleteBackupAsync(_session.RepoPath, backup.RefName, backup.Sha, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Moves the new files to the bin, then runs <paramref name="restore"/>. The bin is first: the restore writes over
    /// a new file that is where a tracked folder was. A cancel works only before the first change. After it, a stop
    /// would leave the new files in the bin and the edits on disk.
    /// </summary>
    private async Task ChangeAsync(
        IReadOnlyList<string> newFiles,
        IReadOnlyList<string> tracked,
        Func<DiscardSteps, Task> restore,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var steps = new DiscardSteps(newFiles, tracked.Count);
        try
        {
            foreach (var file in newFiles)
            {
                _shell.DeleteToRecycleBin(ToFullPath(file));
                steps.FileIsInBin();
            }

            await restore(steps).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw steps.Failed(exception);
        }

        steps.ThrowIfSkipped();
    }

    /// <summary>
    /// The paths that the restore may still write over. The bin and the index take time, and an editor can save a file
    /// then. git cannot lock a file, so a save between this check and the write of git is still lost.
    /// </summary>
    private async Task<IReadOnlyList<string>> SkipChangedAsync(
        IReadOnlyList<string> tracked,
        IReadOnlyDictionary<string, FileStamp?>? shown,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index,
        HashSet<string> checkedLinks,
        DiscardSteps steps)
    {
        var unchanged = new List<string>();
        foreach (var path in tracked)
        {
            // Nothing is allowed to be in the way now: the confirmed new files are in the bin.
            if (await ReadRestoreProblemAsync([path], [], source, index, checkedLinks, CancellationToken.None).ConfigureAwait(false) is not null
                || HasOtherContent(path, shown))
            {
                steps.Skip(path);
            }
            else
            {
                unchanged.Add(path);
            }
        }

        return unchanged;
    }

    // A file that is gone has nothing to lose.
    private bool HasOtherContent(string path, IReadOnlyDictionary<string, FileStamp?>? shown) =>
        shown is not null && shown.TryGetValue(path, out var stamp) && ReadStamp(path) is { } now && now != stamp;

    /// <summary>
    /// The files of <paramref name="paths"/> as the question shows them. Read them before the question and pass them
    /// to the discard: it refuses when one of them is different then.
    /// </summary>
    /// <param name="shownDeleted">
    /// The files that the list shows as deleted. They must not be on disk, also when the list is older than the disk.
    /// </param>
    public IReadOnlyDictionary<string, FileStamp?> ReadStamps(IReadOnlyList<string> paths, IReadOnlyCollection<string> shownDeleted)
    {
        var stamps = new Dictionary<string, FileStamp?>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            stamps[path] = shownDeleted.Contains(path) ? null : ReadStamp(path);
        }

        return stamps;
    }

    private FileStamp? ReadStamp(string path)
    {
        var file = new FileInfo(ToFullPath(path));
        return file.Exists ? new FileStamp(file.Length, file.LastWriteTimeUtc) : null;
    }

    private void ThrowIfFilesChanged(IReadOnlyDictionary<string, FileStamp?>? shown)
    {
        foreach (var (path, stamp) in shown ?? new Dictionary<string, FileStamp?>())
        {
            if (ReadStamp(path) != stamp)
            {
                // A refresh does not help here: the list stays the same while the link is there.
                if (stamp is null && FindLinkAbove(path) is { } link)
                {
                    throw new InvalidOperationException(
                        $"Nothing was discarded. '{link}' is a link to another folder. Remove the link, then discard again.");
                }

                throw new InvalidOperationException(stamp is null
                    ? $"Nothing was discarded. '{path}' is on disk again. Refresh, then discard again."
                    : $"Nothing was discarded. '{path}' changed while the question was open. If a program still writes to it, stop that program, then discard again.");
            }
        }
    }

    private string? FindLinkAbove(string path)
    {
        for (var slash = path.IndexOf('/'); slash > 0; slash = path.IndexOf('/', slash + 1))
        {
            if (new DirectoryInfo(ToFullPath(path[..slash])).LinkTarget is not null)
            {
                return path[..slash];
            }
        }

        return null;
    }

    private static void ThrowIfWindowsReadsAnotherName(IReadOnlyList<string> paths)
    {
        if (DiscardCopyOps.FindAnotherNameOnWindows(paths) is { } unsafePath)
        {
            throw new InvalidOperationException(
                $"Nothing was discarded. Windows reads the name '{unsafePath}' as another file. Delete it with the program that made it, then discard again.");
        }
    }

    private async Task ThrowIfRestoreCannotWorkAsync(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> confirmed,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index,
        HashSet<string> checkedLinks,
        CancellationToken cancellationToken)
    {
        if (await ReadRestoreProblemAsync(paths, confirmed, source, index, checkedLinks, cancellationToken).ConfigureAwait(false) is { } inTheWay)
        {
            var replaced = paths.FirstOrDefault(path => inTheWay.StartsWith(path + "/", StringComparison.Ordinal));
            throw new InvalidOperationException(replaced is null
                ? $"Nothing was discarded. Git does not have '{inTheWay}', and the discard would destroy it. Move it, then discard again."
                : $"Nothing was discarded. '{replaced}' is now a folder, and restoring the file would destroy '{inTheWay}' in it. Move the folder, then discard again.");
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

    private async Task RemoveFromIndexAsync(IReadOnlyList<string> paths, Action<string>? onOutput, DiscardSteps steps)
    {
        if (paths.Count == 0)
        {
            return;
        }

        // It keeps the disk. "git rm --cached" refuses a path outside the sparse cone, and its --sparse needs Git 2.34.
        await _session.Runner.RunAsync(
            _session.RepoPath,
            ["update-index", "--force-remove", "-z", "--stdin"],
            new GitOptions { StandardInput = string.Concat(paths.Select(path => path + "\0")) },
            cancellationToken: CancellationToken.None,
            onOutput: onOutput).ConfigureAwait(false);
        steps.RemovedFromIndex(paths.Count);
    }

    /// <summary>
    /// The first thing on disk that "git restore" of the paths destroys or writes through, and that is not in
    /// <paramref name="confirmed"/>: a file or a link where a parent folder must be, the content of a folder where a
    /// file must be, a file that <paramref name="source"/> or <paramref name="index"/> does not have, or a link to a
    /// folder where a file must be.
    /// </summary>
    /// <param name="checkedLinks">The links to a folder that git removes itself. A second check starts no process for them.</param>
    private async Task<string?> ReadRestoreProblemAsync(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> confirmed,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index,
        HashSet<string> checkedLinks,
        CancellationToken cancellationToken)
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
                else if (isFolder)
                {
                    if (!checkedLinks.Contains(path)
                        && !await IsGitSymlinkAsync(path, source, index, cancellationToken).ConfigureAwait(false))
                    {
                        return part;
                    }

                    checkedLinks.Add(path);
                }
                else if ((isLink || File.Exists(full)) && !(source.ContainsKey(path) && index.ContainsKey(path)))
                {
                    return part;
                }
            }
        }

        return null;
    }

    // A link to a folder. git removes a symbolic link itself, but it deletes the files behind a junction. It sees a
    // junction as a folder, so it reports the tracked path as deleted.
    private async Task<bool> IsGitSymlinkAsync(
        string path,
        Dictionary<string, Entry> source,
        Dictionary<string, Entry> index,
        CancellationToken cancellationToken)
    {
        if (!index.TryGetValue(path, out var indexed)
            || !source.TryGetValue(path, out var restored)
            || indexed.IsSubmodule
            || restored.IsSubmodule)
        {
            return false;
        }

        // Where git has a file, it must say that the type changed. A junction is "deleted" for it.
        var tracksLink = indexed.IsSymlink || restored.IsSymlink;
        var found = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["diff-files", "--name-only", tracksLink ? "--diff-filter=D" : "--diff-filter=T", "-z", "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return tracksLink ? found.StandardOutput.Length == 0 : found.StandardOutput.Length > 0;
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
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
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
                line.StartsWith(SymlinkMode, StringComparison.Ordinal),
                stage != '0',
                previous.HasOurs || stage == '2');
        }

        return entries;
    }

    private string ToFullPath(string relativePath) => ToFullPath(_session.RepoPath, relativePath);

    // Git paths use '/'. Only '/' is a separator: on Linux and macOS a backslash in a name is a normal character.
    internal static string ToFullPath(string repoPath, string relativePath) =>
        Path.Combine(repoPath, relativePath.Replace('/', Path.DirectorySeparatorChar));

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
