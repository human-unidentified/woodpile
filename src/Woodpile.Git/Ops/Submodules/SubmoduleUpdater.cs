using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Does the work of "git submodule update --recursive", but checks each submodule right before its move, so the move
/// loses no commit and no file outside git.
/// </summary>
internal sealed class SubmoduleUpdater
{
    private readonly GitRunner _runner;
    private readonly bool _manual;
    private readonly Action<string>? _onOutput;

    /// <param name="manual">
    /// For the command of the user, which also initializes the submodules ("--init"). The user already confirmed the
    /// loss of commits that no ref has.
    /// </param>
    public SubmoduleUpdater(GitRunner runner, bool manual = false, Action<string>? onOutput = null)
    {
        _runner = runner;
        _manual = manual;
        _onOutput = onOutput;
    }

    /// <returns>Why some submodules did not move, or null.</returns>
    public async Task<string?> UpdateAsync(string repoPath, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        try
        {
            await UpdateChildrenAsync(repoPath, "", problems, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!_manual || problems.Count > 0)
        {
            problems.Add("stopped");
        }

        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <param name="parent">A repository that is already on its final commit.</param>
    private async Task UpdateChildrenAsync(string parent, string prefix, List<string> problems, CancellationToken cancellationToken)
    {
        var index = await ReadAsync(parent, ["ls-files", "--stage", "-z"], cancellationToken).ConfigureAwait(false);
        // "160000 sha 0<tab>path". git does not update a submodule in a conflict, which has another stage.
        var links = index.StandardOutput.Split('\0')
            .Where(entry => entry.StartsWith("160000 ", StringComparison.Ordinal) && entry.Contains(" 0\t", StringComparison.Ordinal))
            .ToList();
        if (links.Count == 0)
        {
            return;
        }

        if (_manual)
        {
            await new SubmoduleOps(_runner).InitAsync(parent, _onOutput, cancellationToken).ConfigureAwait(false);
        }

        var names = await ReadUpdatedNamesAsync(parent, cancellationToken).ConfigureAwait(false);
        foreach (var link in links)
        {
            var tab = link.IndexOf('\t');
            var path = link[(tab + 1)..];
            if (!names.TryGetValue(path, out var submodule))
            {
                continue;
            }

            try
            {
                var target = link.Split(' ')[1];
                if (await MoveAsync(parent, path, submodule, target, prefix + path, cancellationToken).ConfigureAwait(false) is { } problem)
                {
                    problems.Add(problem);
                }
                else
                {
                    await UpdateChildrenAsync(Path.GetFullPath(path, parent), $"{prefix}{path}/", problems, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is GitException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                problems.Add($"{prefix}{path}: {UpdateAllOps.ReasonOf(exception)}");
            }
        }
    }

    /// <summary>The only place that moves a submodule.</summary>
    /// <param name="shownPath">The path from the repository of the user.</param>
    /// <returns>Why the submodule did not move, or null.</returns>
    private async Task<string?> MoveAsync(
        string parent,
        string path,
        (string Name, string? Update) submodule,
        string target,
        string shownPath,
        CancellationToken cancellationToken)
    {
        var folder = Path.GetFullPath(path, parent);
        var head = await ReadHeadAsync(folder, cancellationToken).ConfigureAwait(false);
        if (head == target)
        {
            return null;
        }

        if (!_manual
            && await new SubmoduleLossReader(_runner).LosesHeadAsync(parent, path, submodule.Name, target, cancellationToken).ConfigureAwait(false))
        {
            return $"{shownPath} is on a commit that no branch or tag has";
        }

        if (head is null)
        {
            // git checks out a new submodule with "--force".
            if (File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
            {
                return $"files in {shownPath} are in the way";
            }
        }
        else
        {
            if (!await FetchCommitAsync(folder, target, cancellationToken).ConfigureAwait(false))
            {
                return $"the remote of {shownPath} does not have commit {target[..7]}";
            }

            var overwriteCheck = new OverwriteCheck(_runner);
            var stashCheck = new StashLossCheck(_runner);
            if (submodule.Update == "rebase")
            {
                await stashCheck.ForRebaseAsync(folder, target, pull: false, cancellationToken).ConfigureAwait(false);
                await overwriteCheck.ForRebaseAsync(folder, target, forkPoint: null, cancellationToken).ConfigureAwait(false);
            }
            else if (submodule.Update == "merge")
            {
                await stashCheck.ForMergeAsync(folder, target, pull: false, cancellationToken).ConfigureAwait(false);
                await overwriteCheck.ForMergeAsync(folder, target, cancellationToken).ConfigureAwait(false);
                await new HiddenEditCheck(_runner).ForMergeAsync(folder, target, cancellationToken).ConfigureAwait(false);
            }
            else if (await UpdateAllOps.ReadCollisionAsync(_runner, folder, target, shownPath + "/", allowCleanSubmodules: false, cancellationToken).ConfigureAwait(false) is { } collision)
            {
                return collision;
            }
        }

        await new SubmoduleOps(_runner).UpdateOneAsync(parent, path, _onOutput, cancellationToken).ConfigureAwait(false);
        if (_manual)
        {
            // A merge that has nothing to do, or an own command, can leave HEAD where it is.
            return null;
        }

        // With "submodule.<name>.update=merge" the new commit can be another one than the target.
        return await ReadHeadAsync(folder, cancellationToken).ConfigureAwait(false) == head ? $"git did not update {shownPath}" : null;
    }

    /// <returns>Null when the submodule is not on disk.</returns>
    private async Task<string?> ReadHeadAsync(string folder, CancellationToken cancellationToken) =>
        Path.Exists(Path.Combine(folder, ".git"))
            ? (await ReadAsync(folder, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false)).StandardOutput.Trim()
            : null;

    /// <summary>
    /// The names and "update" settings, by path, of the submodules that "git submodule update" does not skip: the
    /// active ones (see "git help submodules") with no "update=none".
    /// </summary>
    private async Task<Dictionary<string, (string Name, string? Update)>> ReadUpdatedNamesAsync(string parent, CancellationToken cancellationToken)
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

        string[] readUpdates = ["--get-regexp", @"^submodule\..*\.update$"];
        var updates = await ReadConfigAsync(parent, readUpdates, cancellationToken).ConfigureAwait(false);
        string[] shared = File.Exists(Path.Combine(parent, ".gitmodules")) ? ["--file", ".gitmodules"] : ["--blob", "HEAD:.gitmodules"];
        var sharedUpdates = await ReadConfigAsync(parent, [.. shared, .. readUpdates], cancellationToken).ConfigureAwait(false);

        return names
            .Where(item => IsActive(item.Key, item.Value) && UpdateOf(item.Value) != "none")
            .ToDictionary(item => item.Key, item => (item.Value, UpdateOf(item.Value)), StringComparer.Ordinal);

        // The config of the user wins over ".gitmodules".
        string? UpdateOf(string name)
        {
            var key = $"submodule.{name}.update\n";
            return (updates.LastOrDefault(entry => entry.StartsWith(key, StringComparison.Ordinal))
                ?? sharedUpdates.LastOrDefault(entry => entry.StartsWith(key, StringComparison.Ordinal)))?[key.Length..];
        }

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
}
