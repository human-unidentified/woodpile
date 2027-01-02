using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Finds the submodule folders that git deletes to write a file in their place. git does not look inside them, also
/// with "--no-overwrite-ignore".
/// </summary>
internal sealed class SubmoduleFolderReader
{
    private const string SubmoduleMode = "160000";
    private const int PathsPerCall = 100;

    private readonly GitRunner _runner;

    public SubmoduleFolderReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <returns>The submodules that lose files when git moves the working tree to the commit.</returns>
    public async Task<IReadOnlyList<string>> ReadLostAsync(string repoPath, string commit, CancellationToken cancellationToken)
    {
        var submodules = (await ReadIndexAsync(repoPath, [], cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.IsSubmodule && Directory.Exists(Path.Combine(repoPath, entry.Path)))
            .Select(entry => entry.Path)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (submodules.Count == 0)
        {
            return [];
        }

        var files = await ReadFilesAtAsync(repoPath, commit, submodules, cancellationToken).ConfigureAwait(false);
        var lost = new List<string>();
        foreach (var path in submodules.Where(path => WithParents(path).Any(files.Contains)))
        {
            if (await HasFilesToLoseAsync(repoPath, path, cancellationToken).ConfigureAwait(false))
            {
                lost.Add(path);
            }
        }

        return lost;
    }

    /// <returns>False when the git folder of the submodule, which git keeps, has everything. True when git cannot say it.</returns>
    public async Task<bool> HasFilesToLoseAsync(string repoPath, string path, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(repoPath, path);
        try
        {
            // Without a ".git" file git would read the parent. A ".git" folder is lost with all its commits.
            if (!File.Exists(Path.Combine(folder, ".git")))
            {
                return Directory.Exists(folder) && WorktreeLossReader.ContainsFilesOrLinks(folder, cancellationToken);
            }

            // "core.worktree" can point to another folder.
            string[] here = ["--work-tree=."];
            var status = await _runner.RunAsync(
                folder,
                [.. here, "status", "--porcelain", "-z", "--untracked-files=normal", "--ignored", "--ignore-submodules=none"],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (status.StandardOutput.Length > 0)
            {
                return true;
            }

            // The status of the submodule shows no ignored files of a nested one, and no edits of a marked file.
            foreach (var entry in await ReadIndexAsync(folder, here, cancellationToken).ConfigureAwait(false))
            {
                if (entry.IsSubmodule
                    ? await HasFilesToLoseAsync(folder, entry.Path, cancellationToken).ConfigureAwait(false)
                    : entry.IsMarked && Path.Exists(Path.Combine(folder, entry.Path)))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <returns>The files of the commit that can be in place of a submodule or of its parent folder.</returns>
    private async Task<HashSet<string>> ReadFilesAtAsync(
        string repoPath,
        string commit,
        IReadOnlyList<string> submodules,
        CancellationToken cancellationToken)
    {
        var ignoreCase = await _runner.RunAsync(
            repoPath,
            ["config", "--type=bool", "--default=false", "--get", "core.ignorecase"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        // A Windows disk ignores the letter case also when this setting is wrong.
        var ignoresCase = OperatingSystem.IsWindows() || ignoreCase.StandardOutput.Trim() == "true";
        var names = ignoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var parents = submodules.SelectMany(path => WithParents(path).Skip(1)).ToHashSet(names);
        var files = new HashSet<string>(names);

        // "ls-tree" finds a path only in its exact letter case, so list each folder level and compare the names here.
        var level = await ReadTreeAsync(repoPath, commit, [], cancellationToken).ConfigureAwait(false);
        while (level.Count > 0)
        {
            files.UnionWith(level.Where(entry => entry.Type == "blob").Select(entry => entry.Path));
            var folders = level.Where(entry => entry.Type == "tree" && parents.Contains(entry.Path)).Select(entry => entry.Path + "/").ToList();
            level = [];
            foreach (var paths in folders.Chunk(PathsPerCall))
            {
                level.AddRange(await ReadTreeAsync(repoPath, commit, paths, cancellationToken).ConfigureAwait(false));
            }
        }

        return files;
    }

    private async Task<List<(string Type, string Path)>> ReadTreeAsync(
        string repoPath,
        string commit,
        string[] folders,
        CancellationToken cancellationToken)
    {
        var tree = await _runner.RunAsync(
            repoPath,
            ["ls-tree", "-z", commit, "--", .. folders],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        // "<mode> <type> <sha>TAB<path>". A symlink is a blob too.
        return tree.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 2))
            .Select(parts => (parts[0].Split(' ')[1], parts[1]))
            .ToList();
    }

    private async Task<List<(string Path, bool IsSubmodule, bool IsMarked)>> ReadIndexAsync(
        string repoPath,
        string[] gitOptions,
        CancellationToken cancellationToken)
    {
        var index = await _runner.RunAsync(
            repoPath,
            [.. gitOptions, "ls-files", "-v", "-s", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        // "<tag> <mode> <sha> <stage>TAB<path>". "S" is skip-worktree, a small letter is assume-unchanged.
        return index.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => (
                line[(line.IndexOf('\t') + 1)..],
                line.AsSpan(2).StartsWith(SubmoduleMode),
                line[0] == 'S' || char.IsAsciiLetterLower(line[0])))
            .ToList();
    }

    private static IEnumerable<string> WithParents(string path)
    {
        yield return path;
        for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            yield return path[..slash];
        }
    }
}
