using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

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
                await CountAsync(folder, ["--walk-reflogs", "refs/stash"], cancellationToken).ConfigureAwait(false) ?? 0)
                { GitDirectory = Path.GetFullPath(folder) }));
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
        var gitlinks = await ReadGitlinksAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        // "git status" fails on them. ReadGitlinkSnapshotAsync refuses the delete when such a folder has files.
        var broken = gitlinks.Where(path => PointsNowhere(Path.Combine(worktreePath, path, ".git"))).ToList();
        IReadOnlyList<string> excluded = broken.Count == 0 ? [] : ["--", ".", .. broken.Select(path => ":(exclude,literal)" + path)];
        var result = await _runner.RunAsync(
            worktreePath,
            ["-c", "status.showUntrackedFiles=normal", "status", "--porcelain=v2", "-z", "--ignore-submodules=none", .. excluded],
            new GitOptions
            {
                BackgroundRead = true,
                AdditionalEnvironment = broken.Count == 0 ? null : new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var listed = submodules.Select(submodule => submodule.Path).ToHashSet(StringComparer.Ordinal);
        var all = 0;
        var files = 0;
        var filePaths = new HashSet<string>(StringComparer.Ordinal);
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
                var pathParts = entries[index].Split(' ', fields[0] switch { "1" => 9, "2" => 10, "u" => 11, _ => 2 });
                if (pathParts.Length > 1)
                {
                    filePaths.Add(pathParts[^1]);
                }
            }

            // A rename has its old path in the next entry.
            if (fields[0] == "2")
            {
                index++;
            }
        }

        foreach (var path in gitlinks)
        {
            var folder = worktreePath;
            var parts = path.Split('/');
            for (var index = 0; index < parts.Length; index++)
            {
                folder = Path.Combine(folder, parts[index]);
                if (!TryGetAttributes(folder, out var attributes) || (attributes & FileAttributes.ReparsePoint) != 0)
                {
                    break;
                }
                if ((attributes & FileAttributes.Directory) == 0)
                {
                    if (index == parts.Length - 1 && !filePaths.Contains(path))
                    {
                        all++;
                        files++;
                    }
                    break;
                }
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

    public async Task<IReadOnlyList<string>> ReadUnsafeGitlinksAsync(
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        CancellationToken cancellationToken = default) =>
        await ScanGitlinksAsync(worktreePath, submodules, [], null, string.Empty, cancellationToken).ConfigureAwait(false);

    private async Task<IReadOnlyList<string>> ScanGitlinksAsync(
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        IReadOnlyList<string> previousPaths,
        HashSet<string>? observedPaths,
        string prefix,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(worktreePath))
        {
            return [];
        }

        var currentPaths = await ReadGitlinksAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        var current = currentPaths.ToHashSet(StringComparer.Ordinal);
        foreach (var path in currentPaths)
        {
            observedPaths?.Add(prefix + path);
        }
        var localPrevious = previousPaths
            .Where(path => path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(path => path[prefix.Length..])
            .Where(path => path.Length > 0);
        var previous = localPrevious
            .Where(path => !submodules.Any(submodule => path.Length > submodule.Path.Length
                && path.StartsWith(submodule.Path + "/", StringComparison.Ordinal)))
            .ToHashSet(StringComparer.Ordinal);
        var paths = currentPaths.Concat(previous).Distinct(StringComparer.Ordinal);
        var unsafePaths = new List<string>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wasCurrent = current.Contains(path);
            var folder = worktreePath;
            try
            {
                var missing = false;
                foreach (var part in path.Split('/'))
                {
                    folder = Path.Combine(folder, part);
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(folder);
                    }
                    catch (FileNotFoundException)
                    {
                        missing = true;
                        break;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        missing = true;
                        break;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        unsafePaths.Add(path);
                        missing = true;
                        break;
                    }
                    if ((attributes & FileAttributes.Directory) == 0)
                    {
                        if (!wasCurrent || !PathText.Same(folder, Path.Combine(worktreePath, path)))
                        {
                            unsafePaths.Add(path);
                        }
                        missing = true;
                        break;
                    }
                }

                if (missing)
                {
                    continue;
                }

                var gitFile = Path.Combine(folder, ".git");
                if (PointsNowhere(gitFile) && Directory.GetFileSystemEntries(folder).Length == 1)
                {
                    continue;
                }

                if (TryGetAttributes(gitFile, out _))
                {
                    var target = ResolveGitDirectory(gitFile);
                    if (submodules.Any(submodule => submodule.Path == path && PathText.Same(submodule.GitDirectory, target)))
                    {
                        if (!wasCurrent)
                        {
                            unsafePaths.Add(path);
                            continue;
                        }
                        if (await IsVerifiedCheckoutAsync(folder, target, cancellationToken).ConfigureAwait(false))
                        {
                            var nestedPrefix = path + "/";
                            var nested = submodules
                                .Where(submodule => submodule.Path.StartsWith(nestedPrefix, StringComparison.Ordinal))
                                .Select(submodule => submodule with { Path = submodule.Path[nestedPrefix.Length..] })
                                .ToList();
                            unsafePaths.AddRange((await ScanGitlinksAsync(folder, nested, previousPaths, observedPaths, prefix + nestedPrefix, cancellationToken).ConfigureAwait(false))
                                .Select(child => nestedPrefix + child));
                            continue;
                        }
                    }
                }

                if (ContainsFilesOrLinks(folder, cancellationToken))
                {
                    unsafePaths.Add(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                unsafePaths.Add(path);
            }
        }

        return unsafePaths;
    }

    internal static bool ContainsFilesOrLinks(string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0
                || (attributes & FileAttributes.Directory) == 0
                || ContainsFilesOrLinks(entry, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    public async Task ThrowIfUnsafeGitlinksAsync(
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        CancellationToken cancellationToken = default)
    {
        var paths = await ReadUnsafeGitlinksAsync(worktreePath, submodules, cancellationToken).ConfigureAwait(false);
        ThrowIfUnsafeGitlinks(paths);
    }

    public async Task<IReadOnlyList<string>> ReadGitlinkSnapshotAsync(
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        CancellationToken cancellationToken = default)
    {
        var observed = new HashSet<string>(StringComparer.Ordinal);
        var unsafePaths = await ScanGitlinksAsync(worktreePath, submodules, [], observed, string.Empty, cancellationToken).ConfigureAwait(false);
        ThrowIfUnsafeGitlinks(unsafePaths);
        return observed.ToList();
    }

    private static void ThrowIfUnsafeGitlinks(IReadOnlyList<string> paths)
    {
        if (paths.Count > 0)
        {
            throw new InvalidOperationException(
                "Nothing was deleted. These submodule paths contain files that were not disclosed, or could not be verified. Check them and move any files out of the worktree before trying again:\n"
                + string.Join("\n", paths));
        }
    }

    /// <summary>Throws when the worktree has more to lose than the question showed.</summary>
    /// <param name="shown">The result of <see cref="ReadChangesAsync"/> that the question showed.</param>
    public async Task ThrowIfChangedAsync(
        string repoPath,
        string worktreePath,
        IReadOnlyList<WorktreeSubmodule> submodules,
        (int All, int Files) shown,
        IReadOnlyList<string>? previousGitlinks = null,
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
            ThrowIfUnsafeGitlinks(await ScanGitlinksAsync(worktreePath, submodules, previousGitlinks ?? [], null, string.Empty, cancellationToken).ConfigureAwait(false));
            return;
        }

        var now = await ReadChangesAsync(worktreePath, submodules, cancellationToken).ConfigureAwait(false);
        // A changed submodule that the question listed is not news. Without any change before, its edits are.
        if ((shown.All == 0 ? now.All : now.Files) > 0)
        {
            throw new InvalidOperationException(
                "Nothing was deleted. Files in this worktree changed while the question was open. Delete it again to see them.");
        }
        ThrowIfUnsafeGitlinks(await ScanGitlinksAsync(worktreePath, submodules, previousGitlinks ?? [], null, string.Empty, cancellationToken).ConfigureAwait(false));
    }

    // Without its ".git" file, git in the folder reads the repository around it.
    private static bool IsWorktree(string path)
    {
        var git = Path.Combine(path, ".git");
        if (!TryGetAttributes(git, out _))
        {
            return false;
        }

        RefuseLink(git);
        return true;
    }

    /// <summary>Works also when the folder of the worktree is gone. git still has its git folder then.</summary>
    private async Task<string?> FindGitDirAsync(string repoPath, string worktreePath, CancellationToken cancellationToken)
    {
        if (IsWorktree(worktreePath))
        {
            var worktreeLink = Path.Combine(worktreePath, ".git");
            var target = ResolveGitDirectory(worktreeLink);
            if (!PathText.Same(worktreeLink, target))
            {
                var backLink = Path.Combine(target, "gitdir");
                if (!TryGetAttributes(backLink, out _))
                {
                    throw new InvalidOperationException("Nothing was deleted. The worktree Git directory does not match its registration.");
                }
                RefuseLink(backLink);
                var registeredLink = Path.GetFullPath(Path.Combine(target, RemovePointerLineEnding(File.ReadAllText(backLink))));
                if (!PathText.Same(worktreeLink, registeredLink))
                {
                    throw new InvalidOperationException("Nothing was deleted. The worktree Git directory does not match its registration.");
                }
            }
        }
        var commonDir = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-common-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var worktrees = Path.GetFullPath(Path.Combine(repoPath, RemoveLineTerminator(commonDir.StandardOutput), "worktrees"));
        if (TryGetAttributes(worktrees, out _))
        {
            RefuseLink(worktrees);
        }
        if (!Directory.Exists(worktrees))
        {
            return null;
        }

        var link = Path.Combine(worktreePath, ".git");
        foreach (var folder in Directory.EnumerateDirectories(worktrees))
        {
            RefuseLink(folder);
            // The path in this file can be relative to its folder.
            var file = Path.Combine(folder, "gitdir");
            if (TryGetAttributes(file, out _))
            {
                RefuseLink(file);
            }
            if (File.Exists(file)
                && PathText.Same(
                    Path.Combine(folder, RemovePointerLineEnding(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false))),
                    link))
            {
                if (IsWorktree(worktreePath) && !PathText.Same(ResolveGitDirectory(Path.Combine(worktreePath, ".git")), folder))
                {
                    throw new InvalidOperationException("Nothing was deleted. The worktree Git directory does not match its registration.");
                }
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

        var places = new List<string> { modules };
        await AddCheckoutPlacesAsync(worktreePath, worktreePath, gitDir, places, cancellationToken).ConfigureAwait(false);
        return places;
    }

    private async Task AddCheckoutPlacesAsync(string checkout, string worktreePath, string gitDir, List<string> places, CancellationToken cancellationToken)
    {
        foreach (var path in await ReadGitlinksAsync(checkout, cancellationToken).ConfigureAwait(false))
        {
            var folder = checkout;
            var safe = true;
            foreach (var part in path.Split('/'))
            {
                folder = Path.Combine(folder, part);
                try
                {
                    var attributes = File.GetAttributes(folder);
                    if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    {
                        safe = false;
                        break;
                    }
                }
                catch (FileNotFoundException)
                {
                    safe = false;
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    safe = false;
                    break;
                }
            }

            if (!safe)
            {
                continue;
            }

            var git = Path.Combine(folder, ".git");
            try
            {
                if (!TryGetAttributes(git, out _))
                {
                    continue;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // No repository to read, but git needs "--force" for it.
            if (PointsNowhere(git))
            {
                places.Add(git);
                continue;
            }

            var target = ResolveGitDirectory(git);
            var allowedRoots = places.Select(place => Path.Combine(place, "modules")).Prepend(Path.Combine(gitDir, "modules"));
            if (!PathText.Same(target, git) && !allowedRoots.Any(root => IsWithin(root, target)))
            {
                throw new InvalidOperationException($"Nothing was deleted. The submodule Git directory cannot be verified: {path}");
            }
            if (!PathText.Same(target, git))
            {
                var configPath = Path.Combine(target, "config");
                RefuseLink(configPath);
                var config = await _runner.RunAsync(worktreePath, ["config", "--null", "--file", configPath, "core.worktree"],
                    new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (config.ExitCode != 0 || !PathText.Same(Path.GetFullPath(Path.Combine(target, config.StandardOutput.TrimEnd('\0'))), folder))
                {
                    throw new InvalidOperationException($"Nothing was deleted. The submodule Git directory does not match its checkout: {path}");
                }
            }
            places.Add(git);
            if (await IsVerifiedCheckoutAsync(folder, target, cancellationToken).ConfigureAwait(false))
            {
                await AddCheckoutPlacesAsync(folder, worktreePath, gitDir, places, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> IsVerifiedCheckoutAsync(string folder, string target, CancellationToken cancellationToken)
    {
        var top = await _runner.RunAsync(folder, ["rev-parse", "--show-toplevel"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (top.ExitCode != 0 || !PathText.Same(RemoveLineTerminator(top.StandardOutput), folder))
        {
            return false;
        }

        var git = await _runner.RunAsync(folder, ["rev-parse", "--absolute-git-dir"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return git.ExitCode == 0 && PathText.Same(RemoveLineTerminator(git.StandardOutput), target);
    }

    internal static string RemoveLineTerminator(string output) => output.EndsWith('\n') ? output[..^1] : output;

    private static string RemovePointerLineEnding(string text) =>
        text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2]
        : text.EndsWith('\n') ? text[..^1]
        : text;

    private async Task<IReadOnlyList<string>> ReadGitlinksAsync(string worktreePath, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        await _runner.RunToStreamAsync(worktreePath, ["ls-files", "--stage", "-z"], output,
            new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false);
        return ParseGitlinks(output.ToArray());
    }

    internal static IReadOnlyList<string> ParseGitlinks(byte[] output)
    {
        var paths = new List<string>();
        var encoding = new UTF8Encoding(false, true);
        var start = 0;
        for (var end = 0; end < output.Length; end++)
        {
            if (output[end] != 0)
            {
                continue;
            }

            var entry = output.AsSpan(start, end - start);
            if (entry.StartsWith("160000 "u8))
            {
                var separator = entry.IndexOf((byte)'\t');
                if (separator < 0)
                {
                    throw new InvalidOperationException("Nothing was deleted. A submodule path could not be verified.");
                }

                try
                {
                    paths.Add(encoding.GetString(entry[(separator + 1)..]));
                }
                catch (DecoderFallbackException)
                {
                    throw new InvalidOperationException(
                        $"Nothing was deleted. A submodule path is not valid UTF-8 and cannot be checked (path bytes: {Convert.ToHexString(entry[(separator + 1)..])}).");
                }
            }
            start = end + 1;
        }

        return paths.Distinct(StringComparer.Ordinal).ToList();
    }

    // The name of a submodule can have "/", so its git folder can be some folders deep.
    private static IEnumerable<string> FindGitFolders(string folder)
    {
        if (TryGetAttributes(folder, out _))
        {
            RefuseLink(folder);
        }
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var head = Path.Combine(folder, "HEAD");
        var objects = Path.Combine(folder, "objects");
        if (TryGetAttributes(head, out _)) { RefuseLink(head); }
        if (TryGetAttributes(objects, out _)) { RefuseLink(objects); }
        return File.Exists(head) && Directory.Exists(objects)
            ? FindGitFolders(Path.Combine(folder, "modules")).Prepend(folder)
            : Directory.EnumerateDirectories(folder).SelectMany(FindGitFolders);
    }

    private static void RefuseLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Nothing was deleted. A submodule or worktree metadata path is a link and cannot be verified: {path}");
        }
    }

    private static bool PointsNowhere(string git)
    {
        if (!File.Exists(git) || (File.GetAttributes(git) & FileAttributes.ReparsePoint) != 0)
        {
            return false;
        }

        var text = RemovePointerLineEnding(File.ReadAllText(git));
        return text.StartsWith("gitdir: ", StringComparison.Ordinal)
            && !Path.Exists(Path.Combine(Path.GetDirectoryName(git)!, text["gitdir: ".Length..]));
    }

    private static string ResolveGitDirectory(string git)
    {
        RefuseLink(git);
        var attributes = File.GetAttributes(git);
        string target;
        if ((attributes & FileAttributes.Directory) != 0)
        {
            target = Path.GetFullPath(git);
        }
        else
        {
            var text = RemovePointerLineEnding(File.ReadAllText(git));
            if (!text.StartsWith("gitdir: ", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Nothing was deleted. The Git directory pointer cannot be verified: {git}");
            }
            target = Path.Combine(Path.GetDirectoryName(git)!, text["gitdir: ".Length..]);
        }

        var root = Path.GetPathRoot(target)!;
        var current = root;
        foreach (var part in target[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            RefuseLink(current);
        }
        return Path.GetFullPath(current);
    }

    private static bool IsWithin(string root, string path)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            attributes = default;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
    }

    private async Task<string> ReadPathAsync(
        string repoPath,
        string worktreePath,
        string gitDir,
        string folder,
        CancellationToken cancellationToken)
    {
        var config = Path.Combine(folder, "config");
        if (TryGetAttributes(config, out _))
        {
            RefuseLink(config);
        }
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--null", "--file", config, "core.worktree"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            var path = Path.GetRelativePath(worktreePath, Path.Combine(folder, result.StandardOutput.TrimEnd('\0'))).Replace('\\', '/');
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
