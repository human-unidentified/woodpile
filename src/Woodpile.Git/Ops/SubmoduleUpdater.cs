using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Does the work of "git submodule update --recursive", but looks first for files outside git that the update would
/// overwrite. The caller checks before for commits that no ref has.
/// </summary>
internal sealed class SubmoduleUpdater
{
    private readonly GitRunner _runner;

    public SubmoduleUpdater(GitRunner runner)
    {
        _runner = runner;
    }

    /// <returns>Why a submodule did not move, or null.</returns>
    public async Task<string?> UpdateAsync(string repoPath, CancellationToken cancellationToken)
    {
        var submodules = new SubmoduleOps(_runner);
        // With "submodule.<name>.update=merge" a submodule can end on another commit than the parent wants.
        var done = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            var moves = new List<Move>();
            if (await PlanAsync(repoPath, "HEAD", "", parentMoves: false, done, moves, cancellationToken).ConfigureAwait(false) is { } problem)
            {
                return problem;
            }

            if (moves.Count == 0)
            {
                return null;
            }

            // A parent comes before its nested submodules.
            foreach (var move in moves)
            {
                await submodules.UpdateOneAsync(move.Parent, move.Path, cancellationToken).ConfigureAwait(false);
                if (await ReadHeadAsync(move.Folder, cancellationToken).ConfigureAwait(false) == move.Head)
                {
                    return $"git did not update {move.ShownPath}";
                }

                done.Add(move.Folder);
            }

            // The next round finds the nested submodules that came with a new commit of their parent.
        }
    }

    /// <summary>Finds the submodules, also nested ones, that are not on the commit that their parent wants.</summary>
    /// <param name="parentCommit">The commit that the parent has after its own move.</param>
    /// <returns>Why the submodules must not move, or null.</returns>
    private async Task<string?> PlanAsync(
        string parent,
        string parentCommit,
        string prefix,
        bool parentMoves,
        HashSet<string> done,
        List<Move> moves,
        CancellationToken cancellationToken)
    {
        var tree = await ReadAsync(parent, ["ls-tree", "-r", "-z", parentCommit], cancellationToken).ConfigureAwait(false);
        HashSet<string>? active = null;
        // "160000 commit sha<tab>path"
        foreach (var entry in tree.StandardOutput.Split('\0').Where(entry => entry.StartsWith("160000 ", StringComparison.Ordinal)))
        {
            var tab = entry.IndexOf('\t');
            var target = entry[..tab].Split(' ')[2];
            var path = entry[(tab + 1)..];
            var folder = Path.GetFullPath(path, parent);
            var shownPath = prefix + path;
            var head = await ReadHeadAsync(folder, cancellationToken).ConfigureAwait(false);
            if (head is null)
            {
                // The index and ".gitmodules" of a parent that moves are still old.
                if (parentMoves)
                {
                    continue;
                }

                active ??= await ReadActivePathsAsync(parent, cancellationToken).ConfigureAwait(false);
                if (!active.Contains(path))
                {
                    continue;
                }

                // git checks out a new submodule with "--force".
                if (File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
                {
                    return $"files in {shownPath} are in the way";
                }

                moves.Add(new Move(parent, path, folder, shownPath, Head: null));
                continue;
            }

            var isMove = head != target && !done.Contains(folder);
            if (isMove)
            {
                if (!await FetchCommitAsync(folder, target, cancellationToken).ConfigureAwait(false))
                {
                    return $"the remote of {shownPath} does not have commit {target[..7]}";
                }

                if (await UpdateAllOps.ReadCollisionAsync(_runner, folder, target, shownPath + "/", cancellationToken).ConfigureAwait(false) is { } collision)
                {
                    return collision;
                }

                moves.Add(new Move(parent, path, folder, shownPath, head));
            }

            if (await PlanAsync(folder, isMove ? target : "HEAD", shownPath + "/", isMove, done, moves, cancellationToken).ConfigureAwait(false) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <returns>Null when the submodule is not on disk.</returns>
    private async Task<string?> ReadHeadAsync(string folder, CancellationToken cancellationToken) =>
        Path.Exists(Path.Combine(folder, ".git"))
            ? (await ReadAsync(folder, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false)).StandardOutput.Trim()
            : null;

    /// <summary>The submodules that "git submodule update" does not skip. See "Active submodules" in "git help submodules".</summary>
    private async Task<HashSet<string>> ReadActivePathsAsync(string parent, CancellationToken cancellationToken)
    {
        var names = await new SubmoduleLossReader(_runner).ReadNamesAsync(parent, cancellationToken).ConfigureAwait(false);
        var flags = await ReadConfigAsync(parent, ["--type=bool", "--get-regexp", @"^submodule\..*\.active$"], cancellationToken).ConfigureAwait(false);
        var urls = await ReadConfigAsync(parent, ["--get-regexp", @"^submodule\..*\.url$"], cancellationToken).ConfigureAwait(false);
        var patterns = await ReadConfigAsync(parent, ["--get-all", "submodule.active"], cancellationToken).ConfigureAwait(false);
        var matches = patterns.Length == 0
            ? null
            : (await _runner.RunAsync(
                    parent,
                    ["ls-files", "-z", "--", .. patterns],
                    new GitOptions
                    {
                        BackgroundRead = true,
                        AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
                    },
                    cancellationToken: cancellationToken).ConfigureAwait(false))
                .StandardOutput.Split('\0').ToHashSet(StringComparer.Ordinal);

        return names.Where(item => IsActive(item.Key, item.Value)).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);

        bool IsActive(string path, string name)
        {
            var key = $"submodule.{name}.active\n";
            return flags.LastOrDefault(entry => entry.StartsWith(key, StringComparison.Ordinal)) is { } flag
                ? flag == key + "true"
                : matches?.Contains(path) ?? urls.Any(entry => entry.StartsWith($"submodule.{name}.url\n", StringComparison.Ordinal));
        }
    }

    private async Task<string[]> ReadConfigAsync(string folder, string[] arguments, CancellationToken cancellationToken) =>
        (await TryReadAsync(folder, ["config", "-z", .. arguments], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <returns>False when the remote does not give the commit.</returns>
    private async Task<bool> FetchCommitAsync(string folder, string sha, CancellationToken cancellationToken)
    {
        if (await HasCommitAsync(folder, sha, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        await _runner.RunAsync(folder, ["fetch", "--quiet"], cancellationToken: cancellationToken).ConfigureAwait(false);
        if (await HasCommitAsync(folder, sha, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // The commit can be on no branch, for example after a rebase in the submodule.
        var remotes = (await ReadAsync(folder, ["remote"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await _runner.RunAsync(
            folder,
            ["fetch", "--quiet", remotes.Length == 1 ? remotes[0] : "origin", sha],
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return await HasCommitAsync(folder, sha, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> HasCommitAsync(string folder, string sha, CancellationToken cancellationToken) =>
        (await TryReadAsync(folder, ["rev-parse", "--verify", "--quiet", sha + "^{commit}"], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    private Task<GitResult> ReadAsync(string folder, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(folder, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken);

    /// <summary>For a command with exit code 1 when it finds nothing.</summary>
    private Task<GitResult> TryReadAsync(string folder, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            folder,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken);

    /// <param name="ShownPath">The path from the repository of the user.</param>
    /// <param name="Head">The commit before the move, or null when the submodule is not on disk.</param>
    private sealed record Move(string Parent, string Path, string Folder, string ShownPath, string? Head);
}
