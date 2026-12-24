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
        var submodules = new List<WorktreeSubmodule>();
        foreach (var folder in places.SelectMany(FindGitFolders))
        {
            submodules.Add(new WorktreeSubmodule(
                await ReadPathAsync(repoPath, worktreePath, gitDir, folder, cancellationToken).ConfigureAwait(false),
                await CountAsync(folder, ["HEAD", "--branches", "--tags", "--not", "--remotes"], cancellationToken).ConfigureAwait(false),
                await CountAsync(folder, ["--walk-reflogs", "refs/stash"], cancellationToken).ConfigureAwait(false) ?? 0));
        }

        return submodules.OrderBy(submodule => submodule.Path, StringComparer.Ordinal).ToList();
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
    public async Task<int> CountChangesAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        // The git config can hide changes in a submodule and new files. git deletes new files that it hides without a
        // word. "-c" also reaches the submodules.
        var result = await _runner.RunAsync(
            worktreePath,
            ["-c", "status.showUntrackedFiles=normal", "status", "--porcelain", "--ignore-submodules=none"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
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
    /// <param name="changesConfirmed">True when the user agreed to lose the uncommitted changes.</param>
    public async Task ThrowIfChangedAsync(
        string repoPath,
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        bool changesConfirmed,
        CancellationToken cancellationToken = default)
    {
        if ((await ReadSubmodulesAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false)).Except(submodules).Any())
        {
            throw new InvalidOperationException(
                "Nothing was deleted. The submodules of this worktree changed while the question was open. Delete it again to see them.");
        }

        if (!changesConfirmed && Directory.Exists(worktreePath) && await CountChangesAsync(worktreePath, cancellationToken).ConfigureAwait(false) > 0)
        {
            throw new InvalidOperationException(
                "Nothing was deleted. Files in this worktree changed while the question was open. Delete it again to see them.");
        }
    }

    /// <summary>Works also when the folder of the worktree is gone. git still has its git folder then.</summary>
    private async Task<string?> FindGitDirAsync(string repoPath, string worktreePath, CancellationToken cancellationToken)
    {
        if (Directory.Exists(worktreePath))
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
        if (!Directory.Exists(worktreePath))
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
