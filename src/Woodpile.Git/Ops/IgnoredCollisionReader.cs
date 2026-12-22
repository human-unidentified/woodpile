using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds the ignored files that a reset to a commit overwrites or deletes.</summary>
public sealed class IgnoredCollisionReader
{
    private const string SubmoduleMode = ":160000";

    private readonly GitRunner _runner;

    public IgnoredCollisionReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <returns>
    /// Paths relative to the repository, with "/". A path that ends with "/" is an ignored repository inside this one.
    /// </returns>
    public Task<IReadOnlyList<string>> ReadAsync(
        string repoPath,
        string commit,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanAsync(repoPath, commit, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<string>> ScanAsync(
        string repoPath,
        string commit,
        CancellationToken cancellationToken)
    {
        // Only a path that is not in the index can hold an untracked file. This keeps the scan small in a large repository.
        var diff = await _runner.RunAsync(
            repoPath,
            ["diff-index", "--cached", "--no-renames", "--diff-filter=D", "-z", commit, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var files = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var listings = new Dictionary<string, FileSystemInfo[]>(StringComparer.Ordinal);
        var fields = diff.StandardOutput.Split('\0');
        for (var index = 0; index + 1 < fields.Length; index += 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!fields[index].StartsWith(SubmoduleMode, StringComparison.Ordinal))
            {
                FindOnDisk(repoPath, fields[index + 1], listings, files, folders);
            }
        }

        var collisions = new SortedSet<string>(StringComparer.Ordinal);
        if (files.Count > 0)
        {
            collisions.UnionWith(await ReadIgnoredAsync(repoPath, files, cancellationToken).ConfigureAwait(false));
        }

        foreach (var folder in folders)
        {
            var result = await _runner.RunAsync(
                repoPath,
                ["ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--", folder + "/"],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            collisions.UnionWith(result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }

        return collisions.ToList();
    }

    /// <summary>
    /// Adds what is on disk in the way of <paramref name="path"/>, with the letter case of the disk:
    /// a file at the path or above it, or a folder at the path.
    /// </summary>
    private static void FindOnDisk(
        string repoPath,
        string path,
        Dictionary<string, FileSystemInfo[]> listings,
        HashSet<string> files,
        HashSet<string> folders)
    {
        var segments = path.Split('/');
        var folder = repoPath;
        var found = string.Empty;
        for (var index = 0; index < segments.Length; index++)
        {
            var name = segments[index];
            var full = Path.Combine(folder, name);
            if (!Path.Exists(full))
            {
                return;
            }

            if (!listings.TryGetValue(folder, out var entries))
            {
                entries = new DirectoryInfo(folder).GetFileSystemInfos();
                listings.Add(folder, entries);
            }

            var entry = entries.FirstOrDefault(item => item.Name == name)
                ?? entries.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return;
            }

            found = found.Length == 0 ? entry.Name : $"{found}/{entry.Name}";
            if (entry is not DirectoryInfo || entry.LinkTarget is not null)
            {
                files.Add(found);
                return;
            }

            folder = full;
        }

        folders.Add(found);
    }

    private async Task<IReadOnlyList<string>> ReadIgnoredAsync(
        string repoPath,
        IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        // check-ignore refuses literal pathspec mode. "./" keeps a leading ":" from being pathspec magic.
        var input = string.Concat(paths.Select(path => (path.StartsWith(':') ? "./" + path : path) + "\0"));
        var arguments = new[] { "check-ignore", "-z", "--stdin" };
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions
            {
                BackgroundRead = true,
                ThrowOnError = false,
                StandardInput = input,
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // Exit code 1 means that no path is ignored.
        if (result.ExitCode > 1)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }

        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.StartsWith("./:", StringComparison.Ordinal) ? path[2..] : path)
            .ToList();
    }
}
