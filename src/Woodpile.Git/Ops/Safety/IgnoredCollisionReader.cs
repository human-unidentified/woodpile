using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Finds the ignored files that a reset to a commit overwrites or deletes. A stash keeps only the plain case:
/// an ignored file or symlink at exactly the path that the commit tracks. Every other shape is refused.
/// </summary>
public sealed class IgnoredCollisionReader
{
    private const string SubmoduleMode = "160000";

    private readonly GitRunner _runner;

    public IgnoredCollisionReader(GitRunner runner)
    {
        _runner = runner;
    }

    public Task<RestoreScan> ReadAsync(
        string repoPath,
        string commit,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanAsync(repoPath, commit, cancellationToken), cancellationToken);

    private async Task<RestoreScan> ScanAsync(string repoPath, string commit, CancellationToken cancellationToken)
    {
        // Only these paths can have something else on disk than the index says, so the scan stays small in a
        // large repository: not in the index but in the commit or in HEAD, or of another type on disk.
        var inCommit = await ReadRawDiffAsync(
            repoPath, ["diff-index", "--cached", "--no-renames", "-z", commit, "--"], cancellationToken).ConfigureAwait(false);
        var inHead = await ReadRawDiffAsync(
            repoPath, ["diff-index", "--cached", "--no-renames", "-z", "HEAD", "--"], cancellationToken).ConfigureAwait(false);
        var onDisk = await ReadRawDiffAsync(
            repoPath, ["diff-files", "--no-renames", "-z"], cancellationToken).ConfigureAwait(false);
        if (await ReadJunctionAboveAsync(repoPath, inCommit.Concat(onDisk).Select(entry => entry.Path), cancellationToken)
            .ConfigureAwait(false) is { } junction)
        {
            return Refuse($"{junction} is a junction to another folder.");
        }

        var submodules = inCommit.Concat(inHead)
            .Where(entry => entry.NewMode == SubmoduleMode)
            .Select(entry => entry.Path)
            .ToHashSet(StringComparer.Ordinal);
        var candidates = new SortedDictionary<string, (bool InCommit, bool Submodule)>(StringComparer.Ordinal);
        foreach (var entry in inCommit.Where(entry => entry.Status == 'D'))
        {
            candidates[entry.Path] = (true, entry.OldMode == SubmoduleMode);
        }

        foreach (var entry in inHead.Where(entry => entry.Status == 'D').Concat(onDisk.Where(entry => entry.Status is 'D' or 'T')))
        {
            candidates.TryAdd(entry.Path, (false, entry.OldMode == SubmoduleMode));
        }

        var listings = new Dictionary<string, FileSystemInfo[]>(StringComparer.Ordinal);
        var files = new SortedSet<string>(StringComparer.Ordinal);
        var parentFiles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (path, candidate) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segments = path.Split('/');
            var folder = repoPath;
            var found = string.Empty;
            string? repository = null;
            for (var index = 0; index < segments.Length; index++)
            {
                var entry = FindEntry(folder, segments[index], listings);
                if (entry is null)
                {
                    break;
                }

                found = found.Length == 0 ? entry.Name : $"{found}/{entry.Name}";
                var last = index == segments.Length - 1;
                var isFolder = entry is DirectoryInfo;
                if (isFolder && entry.LinkTarget is not null)
                {
                    // git treats a junction as a normal folder, so a reset would change files outside the repository.
                    if (!await IsFileForGitAsync(repoPath, found, cancellationToken).ConfigureAwait(false))
                    {
                        return Refuse($"{found} is a junction to another folder.");
                    }

                    isFolder = false;
                }

                if (isFolder && !last)
                {
                    if (submodules.Contains(found) || Path.Exists(Path.Combine(entry.FullName, ".git")))
                    {
                        repository ??= found;
                    }

                    folder = entry.FullName;
                    continue;
                }

                if (repository is not null)
                {
                    return Refuse($"The folder {repository} is a git repository.");
                }

                if (!isFolder)
                {
                    if (!last)
                    {
                        parentFiles.Add(found);
                    }
                    else
                    {
                        // A tracked file that is not in the commit is safe: git stash keeps it itself.
                        if (candidate.InCommit)
                        {
                            files.Add(found);
                        }
                    }
                }
                else if (!candidate.Submodule
                    && await ReadFolderProblemAsync(repoPath, found, cancellationToken).ConfigureAwait(false) is { } problem)
                {
                    return Refuse(problem);
                }

                break;
            }
        }

        // A rename that changes only the letter case leaves a tracked file at the path of the commit.
        var sameName = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        foreach (var added in inCommit.Where(entry => entry.Status == 'A' && sameName.Contains(entry.Path)))
        {
            if (ReadDiskPath(repoPath, added.Path, listings) is { } onDiskPath)
            {
                files.Remove(onDiskPath);
            }
        }

        foreach (var parentFile in parentFiles.ToList())
        {
            // A tracked file is safe: git stash keeps it itself.
            var tracked = await ListFilesAsync(repoPath, ["--cached"], parentFile, cancellationToken).ConfigureAwait(false);
            if (tracked.Contains(parentFile))
            {
                parentFiles.Remove(parentFile);
            }
        }

        var ignored = files.Count + parentFiles.Count == 0
            ? []
            : await ReadIgnoredAsync(_runner, repoPath, files.Concat(parentFiles), cancellationToken).ConfigureAwait(false);
        if (ignored.FirstOrDefault(parentFiles.Contains) is { } parent)
        {
            return Refuse($"The restore needs a folder where the ignored file {parent} is.");
        }

        if (ignored.Count > 0
            && await ReadSparseProblemAsync(repoPath, ignored, cancellationToken).ConfigureAwait(false) is { } sparse)
        {
            return Refuse(sparse);
        }

        return new RestoreScan(ignored, null);
    }

    private static RestoreScan Refuse(string problem) => RestoreScan.Refused($"{problem} Move it, then restore again.");

    /// <summary>The entry on disk, with the letter case of the disk.</summary>
    private static FileSystemInfo? FindEntry(string folder, string name, Dictionary<string, FileSystemInfo[]> listings)
    {
        var full = Path.Combine(folder, name);
        // Path.Exists is false for a symlink with a missing target.
        if (!Path.Exists(full) && new FileInfo(full).LinkTarget is null)
        {
            return null;
        }

        if (!listings.TryGetValue(folder, out var entries))
        {
            entries = new DirectoryInfo(folder).GetFileSystemInfos();
            listings.Add(folder, entries);
        }

        return entries.FirstOrDefault(item => item.Name == name)
            ?? entries.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The path with the letter case of the disk, or null when it is not there.</summary>
    private static string? ReadDiskPath(string repoPath, string path, Dictionary<string, FileSystemInfo[]> listings)
    {
        var folder = repoPath;
        var names = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            if (FindEntry(folder, segment, listings) is not { } entry)
            {
                return null;
            }

            names.Add(entry.Name);
            folder = entry.FullName;
        }

        return string.Join('/', names);
    }

    /// <summary>A junction above a path that the reset or the stash can write. Also above tracked files.</summary>
    private async Task<string?> ReadJunctionAboveAsync(string repoPath, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var folders = paths
            .SelectMany(path => Enumerable.Range(0, path.Length).Where(end => path[end] == '/').Select(end => path[..end]))
            .Distinct()
            .Order(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            // git lists a symlink by its own name, and a junction only by what is inside.
            if (new DirectoryInfo(Path.Combine(repoPath, folder)).LinkTarget is not null
                && !(await ListFilesAsync(repoPath, ["--cached", "--others"], folder, cancellationToken).ConfigureAwait(false))
                    .Contains(folder))
            {
                return folder;
            }
        }

        return null;
    }

    internal async Task<bool> IsFileForGitAsync(string repoPath, string path, CancellationToken cancellationToken)
    {
        var listed = await ListFilesAsync(repoPath, ["--cached", "--others"], path, cancellationToken).ConfigureAwait(false);
        return listed.Count > 0 && listed.All(item => item == path);
    }

    private async Task<string?> ReadFolderProblemAsync(string repoPath, string folder, CancellationToken cancellationToken)
    {
        if (Path.Exists(Path.Combine(repoPath, folder, ".git")))
        {
            return $"The folder {folder} is a git repository.";
        }

        var untracked = await ListFilesAsync(repoPath, ["--others"], folder + "/", cancellationToken).ConfigureAwait(false);
        if (untracked.FirstOrDefault(path => path.EndsWith('/')) is { } repository)
        {
            return $"The folder {repository.TrimEnd('/')} is a git repository.";
        }

        var ignored = await ListFilesAsync(
            repoPath, ["--others", "--ignored", "--exclude-standard"], folder + "/", cancellationToken).ConfigureAwait(false);
        return ignored.Count > 0
            ? $"The folder {folder} holds ignored files, for example {ignored[0][(folder.Length + 1)..]}. The restore needs a file there."
            : null;
    }

    internal async Task<IReadOnlyList<string>> ListFilesAsync(
        string repoPath,
        IReadOnlyList<string> options,
        string path,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "-z", .. options, "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    internal Task<List<(string OldMode, string NewMode, char Status, string Path)>> ReadRawDiffAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        ReadRawDiffAsync(repoPath, arguments, standardInput: null, cancellationToken);

    internal async Task<List<(string OldMode, string NewMode, char Status, string Path)>> ReadRawDiffAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        string? standardInput,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, StandardInput = standardInput },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // ":<old mode> <new mode> <old sha> <new sha> <status>" NUL "<path>" NUL
        var fields = result.StandardOutput.Split('\0');
        var entries = new List<(string, string, char, string)>();
        for (var index = 0; index + 1 < fields.Length; index += 2)
        {
            var header = fields[index];
            entries.Add((header[1..7], header[8..14], header[^1], fields[index + 1]));
        }

        return entries;
    }

    internal static async Task<IReadOnlyList<string>> ReadIgnoredAsync(
        GitRunner runner,
        string repoPath,
        IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        // Without "--no-index", a file where the index has a folder counts as tracked. With it, a tracked file can be
        // reported too, so the caller removes the paths that are in the index.
        // check-ignore refuses literal pathspec mode. "./" keeps a leading ":" from being pathspec magic.
        var input = string.Concat(paths.Select(path => (path.StartsWith(':') ? "./" + path : path) + "\0"));
        var arguments = new[] { "check-ignore", "--no-index", "-z", "--stdin" };
        var result = await runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions
            {
                BackgroundRead = true,
                ThrowOnError = false,
                NormalExitCode = 1,
                StandardInput = input,
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // Exit code 1 means that no path is ignored.
        if (result.ExitCode > 1)
        {
            throw new GitException(runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }

        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.StartsWith("./:", StringComparison.Ordinal) ? path[2..] : path)
            .ToList();
    }

    internal async Task<bool> IsSparseAsync(string repoPath, CancellationToken cancellationToken)
    {
        var sparse = await _runner.RunAsync(
            repoPath,
            ["config", "--bool", "core.sparseCheckout"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return sparse.StandardOutput.Trim() == "true";
    }

    /// <summary>"git add" and "git stash" do not work on a path outside a sparse checkout.</summary>
    private async Task<string?> ReadSparseProblemAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        if (!await IsSparseAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var arguments = new[] { "add", "--dry-run", "--force", "--pathspec-from-file=-", "--pathspec-file-nul" };
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false, StandardInput = string.Concat(paths.Select(path => path + "\0")) },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return null;
        }

        var lines = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.FirstOrDefault(paths.Contains) is { } outside
            ? $"{outside} is outside the sparse checkout."
            : throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }
}
