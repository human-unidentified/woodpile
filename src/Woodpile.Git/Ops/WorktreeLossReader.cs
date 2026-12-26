using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds what a delete of a linked worktree destroys and "git status" does not show.</summary>
public sealed class WorktreeLossReader
{
    private readonly GitRunner _runner;

    public WorktreeLossReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>The submodules that have a git folder of their own, also nested ones.</summary>
    public async Task<IReadOnlyList<WorktreeSubmodule>> ReadSubmodulesAsync(
        string repoPath,
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        var gitDir = await FindGitDirAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false);
        if (gitDir is null)
        {
            return [];
        }

        var places = await ReadPlacesAsync(worktreePath, gitDir, cancellationToken).ConfigureAwait(false);
        var submodules = new List<(string Folder, WorktreeSubmodule Submodule)>();
        foreach (var folder in places.SelectMany(FindGitFolders))
        {
            var path = await ReadPathAsync(repoPath, worktreePath, gitDir, folder, cancellationToken).ConfigureAwait(false);
            var commits = await CountAsync(folder, ["HEAD", "--branches", "--tags", "--not", "--remotes"], cancellationToken).ConfigureAwait(false);
            if (commits > 0)
            {
                // A submodule comes before its nested ones.
                var (parentFolder, parent) = submodules.LastOrDefault(other => folder.StartsWith(other.Folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
                var head = await ReadHeadAsync(folder, cancellationToken).ConfigureAwait(false);
                var isPublished = parent is null
                    ? await SubmoduleLossReader.IsPublishedByParentAsync(_runner, repoPath, [], path, head, cancellationToken).ConfigureAwait(false)
                    : path.StartsWith(parent.Path + "/", StringComparison.Ordinal)
                        && await SubmoduleLossReader.IsPublishedByParentAsync(
                            _runner, parentFolder, SubmoduleLossReader.InGitFolder, path[(parent.Path.Length + 1)..], head, cancellationToken).ConfigureAwait(false);
                if (isPublished)
                {
                    commits = await CountAsync(folder, ["--branches", "--tags", "--not", "--remotes", head], cancellationToken).ConfigureAwait(false);
                }
            }

            submodules.Add((folder, new WorktreeSubmodule(
                path,
                commits,
                await CountAsync(folder, ["--walk-reflogs", "refs/stash"], cancellationToken).ConfigureAwait(false) ?? 0)));
        }

        return submodules.Select(submodule => submodule.Submodule).OrderBy(submodule => submodule.Path, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The submodules of missing worktrees with commits on no remote branch or with stashes. A prune deletes their git
    /// folders.
    /// </summary>
    /// <returns>Each submodule with its full path.</returns>
    public async Task<IReadOnlyList<WorktreeSubmodule>> ReadLostPruneSubmodulesAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var lost = new List<WorktreeSubmodule>();
        foreach (var worktree in await new WorktreeOps(_runner).ListAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            if (worktree.IsPrunable)
            {
                lost.AddRange((await ReadSubmodulesAsync(repoPath, worktree.Path, cancellationToken).ConfigureAwait(false))
                    .Where(submodule => submodule is not { CommitsOnNoRemoteBranch: 0, Stashes: 0 })
                    .Select(submodule => submodule with { Path = Path.GetFullPath(Path.Combine(worktree.Path, submodule.Path)) }));
            }
        }

        return lost;
    }

    /// <summary>
    /// True when git refuses a delete without "--force" because of a submodule. An empty "modules" folder is enough, and
    /// a submodule init that failed leaves one.
    /// </summary>
    public async Task<bool> HasSubmoduleFoldersAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(worktreePath))
        {
            return false;
        }

        var gitDir = await new WorktreeOps(_runner).GetGitDirAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        return (await ReadPlacesAsync(worktreePath, gitDir, cancellationToken).ConfigureAwait(false)).Any(Path.Exists);
    }

    /// <summary>The changed and new files that a delete destroys.</summary>
    public async Task<int> CountChangesAsync(string worktreePath, CancellationToken cancellationToken = default) =>
        (await ReadChangesAsync(worktreePath, [], cancellationToken).ConfigureAwait(false)).All;

    /// <returns>All changes, and the changes without the changed submodules of <paramref name="submodules"/>.</returns>
    public async Task<(int All, int Files)> ReadChangesAsync(
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        CancellationToken cancellationToken = default)
    {
        // The git config can hide changes in a submodule and new files. git deletes new files that it hides without a
        // word. "-c" also reaches the submodules.
        var result = await _runner.RunAsync(
            worktreePath,
            ["-c", "status.showUntrackedFiles=normal", "status", "--porcelain=v2", "-z", "--ignore-submodules=none"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var listed = submodules.Select(submodule => submodule.Path).ToHashSet(StringComparer.Ordinal);
        var all = 0;
        var files = 0;
        var entries = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < entries.Length; index++)
        {
            // "1 XY sub mH mI mW hH hI path", where "sub" starts with "S" for a submodule.
            var fields = entries[index].Split(' ', 9);
            all++;
            // A submodule that is removed, or replaced by a file, is a change of the worktree itself.
            if (fields is not ["1", var state, ['S', ..], _, _, _, _, _, var path]
                || state.AsSpan().ContainsAny('D', 'T')
                || !listed.Contains(path))
            {
                files++;
            }

            // A rename has its old path in the next entry.
            if (fields[0] == "2")
            {
                index++;
            }
        }

        return (all, files);
    }

    /// <summary>One ignored file, or a folder with "/" at the end when only folders are ignored. Null without any.</summary>
    public async Task<string?> ReadIgnoredExampleAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(worktreePath))
        {
            return null;
        }

        // "--directory" does not list what is inside an ignored folder, so a large build folder costs nothing.
        var result = await _runner.RunAsync(
            worktreePath,
            ["ls-files", "--others", "--ignored", "--exclude-standard", "--directory", "--no-empty-directory", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var ignored = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return ignored.FirstOrDefault(path => !path.EndsWith('/')) ?? ignored.FirstOrDefault();
    }

    /// <summary>Throws when the worktree has more to lose than the question showed.</summary>
    /// <param name="shown">The result of <see cref="ReadChangesAsync"/> that the question showed.</param>
    public async Task ThrowIfChangedAsync(
        string repoPath,
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        (int All, int Files) shown,
        CancellationToken cancellationToken = default)
    {
        if ((await ReadSubmodulesAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false)).Except(submodules).Any())
        {
            throw new InvalidOperationException(
                "Nothing was deleted. The submodules of this worktree changed while the question was open. Delete it again to see them.");
        }

        // A question that showed changed files asked the user to lose the changes.
        if (shown.Files > 0 || !Directory.Exists(worktreePath))
        {
            return;
        }

        var now = await ReadChangesAsync(worktreePath, submodules, cancellationToken).ConfigureAwait(false);
        // A changed submodule that the question listed is not news. Without any change before, its edits are.
        if ((shown.All == 0 ? now.All : now.Files) > 0)
        {
            throw new InvalidOperationException(
                "Nothing was deleted. Files in this worktree changed while the question was open. Delete it again to see them.");
        }
    }

    // Without its ".git" file, git in the folder reads the repository around it.
    private static bool IsWorktree(string path) => Path.Exists(Path.Combine(path, ".git"));

    /// <summary>Works also when the folder of the worktree is gone. git still has its git folder then.</summary>
    private async Task<string?> FindGitDirAsync(string repoPath, string worktreePath, CancellationToken cancellationToken)
    {
        if (IsWorktree(worktreePath))
        {
            return await new WorktreeOps(_runner).GetGitDirAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        }

        var commonDir = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-common-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var worktrees = Path.GetFullPath(Path.Combine(repoPath, commonDir.StandardOutput.Trim(), "worktrees"));
        if (!Directory.Exists(worktrees))
        {
            return null;
        }

        var link = Path.GetFullPath(Path.Combine(worktreePath, ".git"));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var folder in Directory.EnumerateDirectories(worktrees))
        {
            // The path in this file can be relative to its folder.
            var file = Path.Combine(folder, "gitdir");
            if (File.Exists(file)
                && string.Equals(
                    Path.GetFullPath(Path.Combine(folder, (await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)).Trim())),
                    link,
                    comparison))
            {
                return folder;
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<string>> ReadPlacesAsync(string worktreePath, string gitDir, CancellationToken cancellationToken)
    {
        var modules = Path.Combine(gitDir, "modules");
        if (!IsWorktree(worktreePath))
        {
            return [modules];
        }

        var index = await _runner.RunAsync(
            worktreePath,
            ["ls-files", "--stage", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        // An old submodule, or one that "git submodule add" took over, has its git folder inside the worktree.
        return index.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("160000 ", StringComparison.Ordinal))
            .Select(line => Path.Combine(worktreePath, line[(line.IndexOf('\t') + 1)..], ".git"))
            .Prepend(modules)
            .ToList();
    }

    // The name of a submodule can have "/", so its git folder can be some folders deep.
    private static IEnumerable<string> FindGitFolders(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return File.Exists(Path.Combine(folder, "HEAD")) && Directory.Exists(Path.Combine(folder, "objects"))
            ? FindGitFolders(Path.Combine(folder, "modules")).Prepend(folder)
            : Directory.EnumerateDirectories(folder).SelectMany(FindGitFolders);
    }

    private async Task<string> ReadPathAsync(
        string repoPath,
        string worktreePath,
        string gitDir,
        string folder,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--file", Path.Combine(folder, "config"), "core.worktree"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            var path = Path.GetRelativePath(worktreePath, Path.Combine(folder, result.StandardOutput.Trim())).Replace('\\', '/');
            if (!Path.IsPathRooted(path) && !path.StartsWith("../", StringComparison.Ordinal))
            {
                return path;
            }
        }

        var modules = Path.Combine(gitDir, "modules");
        return folder.StartsWith(modules, StringComparison.Ordinal)
            ? Path.GetRelativePath(modules, folder).Replace('\\', '/')
            : Path.GetRelativePath(worktreePath, Path.GetDirectoryName(folder)!).Replace('\\', '/');
    }

    private async Task<string> ReadHeadAsync(string gitFolder, CancellationToken cancellationToken)
    {
        var head = await _runner.RunAsync(
            gitFolder,
            [.. SubmoduleLossReader.InGitFolder, "rev-parse", "HEAD"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return head.StandardOutput.Trim();
    }

    private async Task<int?> CountAsync(string gitFolder, IReadOnlyList<string> revisions, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            gitFolder,
            // Without "--work-tree", git fails when the folder of the submodule is gone.
            ["--work-tree=.", "rev-list", "--count", .. revisions],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 128 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 && int.TryParse(result.StandardOutput.Trim(), out var count) ? count : null;
    }
}
