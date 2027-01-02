using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Finds the untracked and ignored files that "git reset --hard" to a commit overwrites or deletes. It looks only at
/// the paths that the commit writes, so it never lists all new files of a large repository.
/// </summary>
public sealed class ResetCollisionReader
{
    private const string SubmoduleMode = "160000";

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly GitRunner _runner;
    private readonly IgnoredCollisionReader _git;

    public ResetCollisionReader(GitRunner runner)
    {
        _runner = runner;
        _git = new IgnoredCollisionReader(runner);
    }

    public Task<ResetScan> ReadAsync(string repoPath, string commit, CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanAsync(repoPath, commit, cancellationToken), cancellationToken);

    /// <summary>For a move that git itself protects: a clean submodule is no loss.</summary>
    internal async Task<ResetScan> ReadExceptCleanSubmodulesAsync(string repoPath, string commit, CancellationToken cancellationToken)
    {
        var scan = await ReadAsync(repoPath, commit, cancellationToken).ConfigureAwait(false);
        return scan with { Files = await RemoveCleanSubmodulesAsync(repoPath, scan.Files, cancellationToken).ConfigureAwait(false) };
    }

    /// <summary>
    /// The same for an operation that writes these paths. Tracked paths are skipped: git protects their changes. But
    /// it deletes the folder of a submodule to write a file there.
    /// </summary>
    internal Task<ResetScan> ReadPathsAsync(
        string repoPath,
        IReadOnlyCollection<WrittenPath> paths,
        CancellationToken cancellationToken) =>
        Task.Run(
            async () =>
            {
                var tracked = await _git.ListFilesAsync(repoPath, ["--cached"], ".", cancellationToken).ConfigureAwait(false);
                var trackedPaths = tracked.ToHashSet(StringComparer.Ordinal);
                string[] trackedFolders =
                [
                    .. paths.Where(item => !item.IsSubmodule && trackedPaths.Contains(item.Path) && Directory.Exists(Path.Combine(repoPath, item.Path)))
                        .Select(item => item.Path)
                        .Distinct(StringComparer.Ordinal),
                ];
                if (trackedFolders.Length > 0)
                {
                    trackedPaths.ExceptWith(
                        await new SubmoduleOps(_runner).ReadSubmodulePathsAsync(repoPath, trackedFolders, cancellationToken).ConfigureAwait(false));
                }

                var written = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var item in paths.Where(item => !trackedPaths.Contains(item.Path)))
                {
                    written[item.Path] = item.IsSubmodule && written.GetValueOrDefault(item.Path, true);
                }

                // git writes a file in conflict also outside a sparse checkout.
                var conflicts = paths.Where(item => item.CanConflict).Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
                var plain = written.Keys.Where(path => !conflicts.Contains(path)).ToList();
                var sparseUnknown = await RemoveOutsideSparseAsync(repoPath, written, plain, cancellationToken).ConfigureAwait(false);
                var scan = await FindLostAsync(repoPath, written, [], sparseUnknown, cancellationToken).ConfigureAwait(false);
                return scan with { Files = await RemoveCleanSubmodulesAsync(repoPath, scan.Files, cancellationToken).ConfigureAwait(false) };
            },
            cancellationToken);

    private async Task<IReadOnlyList<string>> RemoveCleanSubmodulesAsync(
        string repoPath,
        IReadOnlyList<string> lost,
        CancellationToken cancellationToken)
    {
        string[] folders = [.. lost.Where(path => path.EndsWith('/')).Select(path => path.TrimEnd('/'))];
        if (folders.Length == 0)
        {
            return lost;
        }

        var reader = new SubmoduleFolderReader(_runner);
        var clean = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in await new SubmoduleOps(_runner).ReadSubmodulePathsAsync(repoPath, folders, cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.HasFilesToLoseAsync(repoPath, path, cancellationToken).ConfigureAwait(false))
            {
                clean.Add(path + "/");
            }
        }

        return lost.Where(path => !clean.Contains(path)).ToList();
    }

    private async Task<ResetScan> ScanAsync(string repoPath, string commit, CancellationToken cancellationToken)
    {
        // The old side is the commit, the new side is the index. So "D" is only in the commit, "A" only in the index.
        var changes = await _git.ReadRawDiffAsync(
            repoPath,
            ["diff-index", "--cached", "--no-renames", "--ita-invisible-in-index", "--ignore-submodules=none", "-z", commit, "--"],
            cancellationToken).ConfigureAwait(false);
        var onDisk = await _git.ReadRawDiffAsync(
            repoPath,
            ["diff-files", "--no-renames", "--ignore-submodules=dirty", "--diff-filter=AD", "-z"],
            cancellationToken).ConfigureAwait(false);

        // "A" is a file after "git add -N". The index has only its name, and the reset deletes it.
        var intentToAdd = onDisk.Where(entry => entry.Status == 'A').ToList();
        var notInIndex = changes.Where(entry => entry.Status == 'D').Concat(intentToAdd).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var notInCommit = changes.Where(entry => entry.Status == 'A').Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var written = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in changes.Where(entry =>
            entry.Status == 'D' || (entry.NewMode == SubmoduleMode && entry.OldMode != SubmoduleMode && entry.Status != 'A')))
        {
            written[entry.Path] = entry.OldMode == SubmoduleMode;
        }

        // git leaves alone what is in the place of a tracked file that the commit does not have.
        foreach (var entry in onDisk.Where(entry => entry.Status == 'D' && !notInCommit.Contains(entry.Path)))
        {
            written.TryAdd(entry.Path, entry.OldMode == SubmoduleMode);
        }

        var sparseUnknown = await RemoveOutsideSparseAsync(repoPath, written, written.Keys.ToList(), cancellationToken).ConfigureAwait(false);

        // The reset deletes these files also outside a sparse checkout.
        foreach (var entry in intentToAdd)
        {
            written.TryAdd(entry.Path, false);
        }

        return await FindLostAsync(repoPath, written, notInIndex, sparseUnknown, cancellationToken).ConfigureAwait(false);
    }

    /// <returns>True when git cannot say which of the paths are outside. Then nothing is removed.</returns>
    private async Task<bool> RemoveOutsideSparseAsync(
        string repoPath,
        Dictionary<string, bool> written,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0 || !await _git.IsSparseAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var inside = await ReadPathsInSparseCheckoutAsync(repoPath, paths, cancellationToken).ConfigureAwait(false);
        foreach (var path in paths.Where(path => inside?.Contains(path) == false))
        {
            written.Remove(path);
        }

        return inside is null;
    }

    /// <param name="written">The paths that git writes. The value is true for a submodule.</param>
    private async Task<ResetScan> FindLostAsync(
        string repoPath,
        Dictionary<string, bool> written,
        HashSet<string> notInIndex,
        bool sparseUnknown,
        CancellationToken cancellationToken)
    {
        var disk = new Dictionary<string, Dictionary<string, FileSystemInfo>>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, isSubmodule) in written)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segments = path.Split('/');
            var found = string.Empty;
            for (var index = 0; index < segments.Length; index++)
            {
                if (!ListFolder(repoPath, found, disk).TryGetValue(segments[index], out var entry))
                {
                    break;
                }

                found = found.Length == 0 ? entry.Name : $"{found}/{entry.Name}";
                if (entry is not DirectoryInfo || files.Contains(found))
                {
                    files.Add(found);
                    break;
                }

                if (IsLink(entry))
                {
                    // git treats a junction as a normal folder, so the reset would change files outside the repository.
                    if (!await _git.IsFileForGitAsync(repoPath, found, cancellationToken).ConfigureAwait(false))
                    {
                        return new ResetScan([], $"{found} is a junction to another folder. Move it, then try again.");
                    }

                    files.Add(found);
                    break;
                }

                // git keeps the content of a folder where the commit has a submodule.
                if (index == segments.Length - 1 && !isSubmodule)
                {
                    folders.Add(found);
                }
            }
        }

        if (files.Count + folders.Count == 0)
        {
            return new ResetScan([], null);
        }

        var tracked = (await _git.ListFilesAsync(repoPath, ["--cached"], ".", cancellationToken).ConfigureAwait(false))
            .Where(path => !notInIndex.Contains(path))
            .ToHashSet(PathComparer);
        var lost = new SortedSet<string>(files.Where(path => !tracked.Contains(path)), StringComparer.Ordinal);
        if (folders.Count > 0)
        {
            var trackedFolders = ReadParents(tracked);
            foreach (var folder in folders)
            {
                AddFolder(new DirectoryInfo(Path.Combine(repoPath, folder)), folder, tracked, trackedFolders, lost, cancellationToken);
            }
        }

        return new ResetScan(lost.ToList(), null, MayKeepSome: sparseUnknown);
    }

    /// <returns>Null when git cannot say it: "check-rules" needs git 2.41.</returns>
    private async Task<HashSet<string>?> ReadPathsInSparseCheckoutAsync(
        string repoPath,
        IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["sparse-checkout", "check-rules", "-z"],
            new GitOptions
            {
                BackgroundRead = true,
                ThrowOnError = false,
                StandardInput = string.Concat(paths.Select(path => path + "\0")),
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal)
            : null;
    }

    private static Dictionary<string, FileSystemInfo> ListFolder(
        string repoPath,
        string folder,
        Dictionary<string, Dictionary<string, FileSystemInfo>> disk)
    {
        if (!disk.TryGetValue(folder, out var entries))
        {
            entries = new Dictionary<string, FileSystemInfo>(PathComparer);
            foreach (var entry in new DirectoryInfo(Path.Combine(repoPath, folder)).EnumerateFileSystemInfos())
            {
                entries.TryAdd(entry.Name, entry);
            }

            disk.Add(folder, entries);
        }

        return entries;
    }

    private static HashSet<string> ReadParents(IEnumerable<string> paths)
    {
        var parents = new HashSet<string>(PathComparer);
        foreach (var path in paths)
        {
            for (var slash = path.LastIndexOf('/'); slash > 0 && parents.Add(path[..slash]); slash = path.LastIndexOf('/', slash - 1))
            {
            }
        }

        return parents;
    }

    // A folder with no tracked file is one entry. It can be a repository or hold thousands of build files.
    private static void AddFolder(
        DirectoryInfo folder,
        string path,
        HashSet<string> tracked,
        HashSet<string> trackedFolders,
        SortedSet<string> lost,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!trackedFolders.Contains(path))
        {
            if (HasFile(folder))
            {
                lost.Add(path + "/");
            }

            return;
        }

        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            var entryPath = $"{path}/{entry.Name}";
            if (entry is DirectoryInfo inner && !IsLink(entry))
            {
                AddFolder(inner, entryPath, tracked, trackedFolders, lost, cancellationToken);
            }
            else if (!tracked.Contains(entryPath))
            {
                lost.Add(entryPath);
            }
        }
    }

    private static bool HasFile(DirectoryInfo folder) =>
        folder.EnumerateFileSystemInfos().Any(entry => entry is not DirectoryInfo inner || IsLink(entry) || HasFile(inner));

    private static bool IsLink(FileSystemInfo entry) =>
        entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;
}
