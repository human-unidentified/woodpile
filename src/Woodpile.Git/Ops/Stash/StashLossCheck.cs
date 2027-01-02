using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Stops a stash that loses files. When a folder took the place of a tracked file, or a file the place of a tracked
/// folder, "git stash" and every autostash can delete what is in the way without a copy that git can restore.
/// </summary>
internal sealed class StashLossCheck
{
    private const string SubmoduleMode = "160000";
    private const int NamedFiles = 5;
    private const int PathsPerCall = 50;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private readonly GitRunner _runner;
    private readonly IgnoredCollisionReader _git;

    public StashLossCheck(GitRunner runner)
    {
        _runner = runner;
        _git = new IgnoredCollisionReader(runner);
    }

    /// <param name="includeUntracked">The stash saves untracked files. An autostash does not.</param>
    /// <param name="autostash">The operation writes the stash back at once.</param>
    public async Task ForStashAsync(string repoPath, bool includeUntracked, bool autostash, CancellationToken cancellationToken)
    {
        // git itself refuses to stash in a branch with no commit.
        if (await ReadAsync(repoPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false) is null)
        {
            return;
        }

        var blockers = await ReadBlockersAsync(
            repoPath, ["diff-index", "--no-renames", "--ignore-submodules=dirty", "-z", "HEAD", "--"], cancellationToken)
            .ConfigureAwait(false);
        var lost = new SortedSet<string>(StringComparer.Ordinal);
        var plain = new List<string>();
        foreach (var blocker in blockers)
        {
            // git lists nothing of a repository where the index has a file. A symlink is a file for git,
            // also when it points at a repository.
            var full = Path.Combine(repoPath, blocker);
            if (Path.Exists(Path.Combine(full, ".git"))
                && (new DirectoryInfo(full).LinkTarget is null
                    || !await _git.IsFileForGitAsync(repoPath, blocker, cancellationToken).ConfigureAwait(false)))
            {
                lost.Add(blocker + "/");
            }
            else
            {
                plain.Add(blocker);
            }
        }

        foreach (var paths in plain.Chunk(PathsPerCall))
        {
            var untracked = await ListAsync(repoPath, ["--others"], paths, cancellationToken).ConfigureAwait(false);
            if (!includeUntracked)
            {
                lost.UnionWith(untracked);
            }
            else
            {
                // The stash keeps the file that the index has at the path of a folder, so git cannot restore
                // untracked files into that folder. A name with a slash at the end is a repository. No stash saves it.
                var indexed = await ListAsync(repoPath, ["--cached"], paths, cancellationToken).ConfigureAwait(false);
                lost.UnionWith(untracked.Where(path =>
                    path.EndsWith('/') || indexed.Any(file => path.StartsWith(file + "/", PathComparison))));
                lost.UnionWith(await ListAsync(repoPath, ["--others", "--ignored", "--exclude-standard"], paths, cancellationToken)
                    .ConfigureAwait(false));
            }
        }

        if (autostash)
        {
            // Writing the autostash back also restores what only the index has, over ignored files.
            var staged = await ReadBlockersAsync(
                repoPath, ["diff-files", "--no-renames", "--ignore-submodules=all", "-z"], cancellationToken).ConfigureAwait(false);
            foreach (var paths in staged.Except(blockers).Chunk(PathsPerCall))
            {
                lost.UnionWith(await ListAsync(repoPath, ["--others", "--ignored", "--exclude-standard"], paths, cancellationToken)
                    .ConfigureAwait(false));
            }
        }

        if (lost.Count > 0)
        {
            var more = lost.Count > NamedFiles ? $" and {lost.Count - NamedFiles} more" : string.Empty;
            throw new InvalidOperationException(
                "No files were changed. A folder and a file changed places, so a stash would lose these files: "
                + $"{string.Join(", ", lost.Take(NamedFiles))}{more}. Move or delete them, then try again.");
        }
    }

    /// <summary>For a merge that can make an autostash.</summary>
    /// <param name="pull">The merge is a part of "git pull", which has its own setting.</param>
    public async Task ForMergeAsync(string repoPath, string revision, bool pull, CancellationToken cancellationToken)
    {
        var autostash = (pull ? await ReadSwitchAsync(repoPath, "pull.autostash", cancellationToken).ConfigureAwait(false) : null)
            ?? await ReadSwitchAsync(repoPath, "merge.autostash", cancellationToken).ConfigureAwait(false);
        // A merge that has nothing to do makes no stash.
        if (autostash == true
            && await ReadAsync(repoPath, ["merge-base", "--is-ancestor", revision, "HEAD"], cancellationToken).ConfigureAwait(false) is null)
        {
            await ForStashAsync(repoPath, includeUntracked: false, autostash: true, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>For a rebase that can make an autostash.</summary>
    /// <param name="pull">The rebase is a part of "git pull", which has its own setting.</param>
    public async Task ForRebaseAsync(string repoPath, string revision, bool pull, CancellationToken cancellationToken)
    {
        var autostash = (pull ? await ReadSwitchAsync(repoPath, "pull.autostash", cancellationToken).ConfigureAwait(false) : null)
            ?? await ReadSwitchAsync(repoPath, "rebase.autostash", cancellationToken).ConfigureAwait(false);
        if (autostash != true)
        {
            return;
        }

        // A rebase makes its stash also when the branch is up to date. A pull of the checked-out commit runs no rebase.
        if (pull
            && await ReadAsync(repoPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false)
                == await ReadAsync(repoPath, ["rev-parse", "--verify", "--quiet", $"{revision}^{{commit}}"], cancellationToken)
                    .ConfigureAwait(false))
        {
            return;
        }

        await ForStashAsync(repoPath, includeUntracked: false, autostash: true, cancellationToken).ConfigureAwait(false);
    }

    /// <returns>The files and folders on disk that have the place of something else on the old side of the diff.</returns>
    private async Task<IReadOnlyCollection<string>> ReadBlockersAsync(string repoPath, string[] diff, CancellationToken cancellationToken)
    {
        var changes = await _git.ReadRawDiffAsync(repoPath, diff, cancellationToken).ConfigureAwait(false);
        var blockers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (oldMode, _, status, path) in changes.Where(entry => entry.Status is 'D' or 'T'))
        {
            var end = path.IndexOf('/');
            while (end > 0 && Directory.Exists(Path.Combine(repoPath, path[..end])))
            {
                end = path.IndexOf('/', end + 1);
            }

            if (end > 0)
            {
                if (File.Exists(Path.Combine(repoPath, path[..end])))
                {
                    blockers.Add(path[..end]);
                }
            }
            // A submodule is a folder also in git.
            else if (oldMode != SubmoduleMode && Directory.Exists(Path.Combine(repoPath, path)))
            {
                blockers.Add(path);
            }
        }

        return blockers;
    }

    private async Task<string[]> ListAsync(
        string repoPath,
        string[] options,
        string[] paths,
        CancellationToken cancellationToken)
    {
        // The disk can have the name in another letter case than HEAD.
        var magic = PathComparison == StringComparison.Ordinal ? ":(literal)" : ":(icase,literal)";
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "-z", .. options, "--", .. paths.Select(path => magic + path)],
            new GitOptions
            {
                BackgroundRead = true,
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private async Task<bool?> ReadSwitchAsync(string repoPath, string key, CancellationToken cancellationToken) =>
        await ReadAsync(repoPath, ["config", "--type=bool", "--get", key], cancellationToken).ConfigureAwait(false) switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };

    /// <returns>Null when git says no. An answer with no text is an empty string.</returns>
    private async Task<string?> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }
}
