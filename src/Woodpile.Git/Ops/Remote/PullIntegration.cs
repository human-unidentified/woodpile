using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// The second half of a pull: "git merge" or "git rebase" with the settings, checks and messages of "git pull".
/// </summary>
internal sealed class PullIntegration
{
    private const int FatalExitCode = 128;

    private readonly GitRunner _runner;
    private readonly string _repoPath;
    private readonly PullOptions _options;

    public PullIntegration(GitRunner runner, string repoPath, PullOptions options)
    {
        _runner = runner;
        _repoPath = repoPath;
        _options = options;
        string[] source = options.Remote is { } remote && options.RemoteBranch is { } branch
            ? ["--end-of-options", remote, branch]
            : [];
        var strategy = options.Rebase ? "--rebase" : options.FastForwardOnly ? "--ff-only" : "--no-rebase";
        ReflogAction = string.Join(' ', ["pull", strategy, .. MergeOptions(), "--progress", .. source]);
    }

    public string ReflogAction { get; }

    /// <summary>"git pull --ff-only" also prepares a rebase when the config asks for one.</summary>
    public bool Rebasing { get; private set; }

    private bool? Autostash { get; set; }

    /// <summary>Reads the settings and refuses what "git pull" refuses before its fetch.</summary>
    public async Task PrepareAsync(CancellationToken cancellationToken)
    {
        var rebase = await ReadRebaseSettingAsync(cancellationToken).ConfigureAwait(false);
        Rebasing = _options.Rebase || (_options.FastForwardOnly && rebase == true);
        Autostash = await ReadBoolAsync("pull.autostash", cancellationToken).ConfigureAwait(false);

        if ((await ReadAsync(["ls-files", "--unmerged"], cancellationToken).ConfigureAwait(false)) is not null)
        {
            throw Refused("error: Pulling is not possible because you have unmerged files.\nfatal: Exiting because of an unresolved conflict.");
        }

        if (await ReadAsync(["rev-parse", "--verify", "--quiet", "MERGE_HEAD"], cancellationToken).ConfigureAwait(false) is not null)
        {
            throw Refused("fatal: You have not concluded your merge (MERGE_HEAD exists).\nPlease, commit your changes before merging.");
        }

        if (!Rebasing)
        {
            return;
        }

        Autostash ??= await ReadBoolAsync("rebase.autostash", cancellationToken).ConfigureAwait(false) ?? false;
        if (await ReadAsync(["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false) is null
            && await ReadAsync(["ls-files", "--cached"], cancellationToken).ConfigureAwait(false) is not null)
        {
            throw Refused("fatal: Updating an unborn branch with changes added to the index.");
        }

        if (Autostash == false)
        {
            await RequireCleanAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <returns>The mode that "git pull" with no option takes, or null when no setting names one.</returns>
    public async Task<PullStrategy?> ReadConfiguredStrategyAsync(CancellationToken cancellationToken)
    {
        var ff = (await ReadAsync(["config", "--get", "pull.ff"], cancellationToken).ConfigureAwait(false))?.ToLowerInvariant();
        // As in git, "only" wins over a rebase setting.
        if (ff == "only")
        {
            return PullStrategy.FastForwardOnly;
        }

        return await ReadRebaseSettingAsync(cancellationToken).ConfigureAwait(false) switch
        {
            true => PullStrategy.Rebase,
            false => PullStrategy.Merge,
            null => ff is null ? null : PullStrategy.Merge,
        };
    }

    private async Task<bool?> ReadRebaseSettingAsync(CancellationToken cancellationToken)
    {
        var branch = await ReadAsync(["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        var value = (branch is null ? null : await ReadAsync(["config", "--get", $"branch.{branch}.rebase"], cancellationToken).ConfigureAwait(false))
            ?? await ReadAsync(["config", "--get", "pull.rebase"], cancellationToken).ConfigureAwait(false);
        return value is null ? null : value.ToLowerInvariant() is not ("false" or "no" or "off" or "0");
    }

    /// <summary>Merges or rebases the fetched commits. The result of a conflict has exit code 1.</summary>
    /// <param name="settings">The "-c" arguments of the merge or the rebase.</param>
    public async Task<GitResult> RunAsync(
        FetchedPull fetched,
        string[] settings,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        if (fetched.Heads.Count == 0)
        {
            throw Refused(await NothingFetchedAsync(cancellationToken).ConfigureAwait(false));
        }

        if (fetched.Head is null)
        {
            if (fetched.Heads.Count > 1)
            {
                throw Refused("fatal: Cannot merge multiple branches into empty head.");
            }

            return await StartAsync(["merge", "--ff", "FETCH_HEAD"], onOutput, cancellationToken).ConfigureAwait(false);
        }

        var ff = _options.NoFastForward && !_options.Rebase && !_options.FastForwardOnly ? "--no-ff"
            : _options.FastForwardOnly ? "--ff-only"
            : await ReadConfiguredFastForwardAsync(cancellationToken).ConfigureAwait(false);
        if (fetched.Heads.Count > 1 && (_options.Rebase || ff == "--ff-only"))
        {
            throw Refused(_options.Rebase ? "fatal: Cannot rebase onto multiple branches." : "fatal: Cannot fast-forward to multiple branches.");
        }

        var recurse = await ReadBoolAsync("submodule.recurse", cancellationToken).ConfigureAwait(false) == true;
        string[] autostash = Autostash is { } on ? [on ? "--autostash" : "--no-autostash"] : [];
        string[] arguments;
        if (_options.Rebase)
        {
            var upstream = fetched.ForkPoint ?? fetched.Heads[0];
            if (recurse && await TouchesSubmodulesAsync(upstream, cancellationToken).ConfigureAwait(false))
            {
                throw Refused("fatal: cannot rebase with locally recorded submodule modifications");
            }

            arguments = await IsAncestorAsync(fetched.Head, fetched.Heads[0], cancellationToken).ConfigureAwait(false)
                ? [.. settings, "merge", "--progress", "--ff-only", .. autostash, "FETCH_HEAD"]
                : [.. settings, "rebase", .. autostash, "--onto", fetched.Heads[0], upstream];
        }
        else
        {
            arguments = [.. settings, "merge", "--progress", .. MergeOptions().Where(option => option != "--no-ff"), .. ff is null ? [] : new[] { ff }, .. autostash, "FETCH_HEAD"];
        }

        var result = await StartAsync(arguments, onOutput, cancellationToken).ConfigureAwait(false);
        if (recurse && result.ExitCode == 0)
        {
            await _runner.RunAsync(
                _repoPath,
                ["submodule", "update", "--recursive", _options.Rebase ? "--rebase" : "--checkout"],
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }

        return result;
    }

    private IEnumerable<string> MergeOptions()
    {
        if (_options.Rebase || _options.FastForwardOnly)
        {
            yield break;
        }

        if (!_options.CommitMerged)
        {
            yield return "--no-commit";
        }

        if (_options.IncludeMessages)
        {
            yield return "--log";
        }

        if (_options.NoFastForward)
        {
            yield return "--no-ff";
        }
    }

    private async Task<GitResult> StartAsync(string[] arguments, Action<string>? onOutput, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _repoPath,
            arguments,
            new GitOptions
            {
                ThrowOnError = false,
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_REFLOG_ACTION"] = ReflogAction },
            },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        await MergeExitCheck.ThrowUnlessStartedAsync(_runner, _repoPath, arguments, result, MergeExitCheck.MergeOrRebase, allowUnmergedIndex: false, CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    // "git merge" does not read "pull.ff". "only" does not count when the user chose a merge or a rebase.
    private async Task<string?> ReadConfiguredFastForwardAsync(CancellationToken cancellationToken) =>
        (await ReadAsync(["config", "--get", "pull.ff"], cancellationToken).ConfigureAwait(false))?.ToLowerInvariant() switch
        {
            null => null,
            "false" or "no" or "off" or "0" => "--no-ff",
            "true" or "yes" or "on" or "1" or "only" => "--ff",
            _ => throw Refused("fatal: invalid value for 'pull.ff'"),
        };

    private async Task RequireCleanAsync(CancellationToken cancellationToken)
    {
        var status = await _runner.RunAsync(
            _repoPath,
            ["status", "--porcelain", "--untracked-files=no", "--ignore-submodules=all"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var lines = status.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var staged = lines.Any(line => line[0] != ' ');
        var unstaged = lines.Any(line => line.Length > 1 && line[1] != ' ');
        if (!staged && !unstaged)
        {
            return;
        }

        var reason = unstaged ? "You have unstaged changes." : "Your index contains uncommitted changes.";
        throw Refused($"error: cannot pull with rebase: {reason}\nerror: Please commit or stash them.");
    }

    private async Task<string> NothingFetchedAsync(CancellationToken cancellationToken)
    {
        if (_options.Remote is not null)
        {
            return "There are no candidates for merging among the refs that you just fetched.";
        }

        if (await ReadAsync(["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false) is not { } branch)
        {
            return "You are not currently on a branch.\nPlease specify which branch you want to merge with.\nSee git-pull(1) for details.";
        }

        return await ReadAsync(["config", "--get", $"branch.{branch}.merge"], cancellationToken).ConfigureAwait(false) is { } merged
            ? $"Your configuration specifies to merge with the ref '{merged}'\nfrom the remote, but no such ref was fetched."
            : "There is no tracking information for the current branch.\nPlease specify which branch you want to merge with.\nSee git-pull(1) for details."
                + $"\n\nIf you wish to set tracking information for this branch you can do so with:\n\n    git branch --set-upstream-to=<remote>/<branch> {branch}";
    }

    private async Task<bool> TouchesSubmodulesAsync(string upstream, CancellationToken cancellationToken)
    {
        var log = await ReadAsync(["log", "--no-show-signature", "--format=", "--raw", "--no-renames", $"{upstream}..HEAD", "--"], cancellationToken).ConfigureAwait(false);
        return log?.Split('\n').Any(line => line.StartsWith(':') && line[..Math.Min(line.Length, 15)].Contains("160000", StringComparison.Ordinal)) == true;
    }

    private async Task<bool> IsAncestorAsync(string ancestor, string commit, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _repoPath,
            ["merge-base", "--is-ancestor", ancestor, commit],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    private async Task<bool?> ReadBoolAsync(string key, CancellationToken cancellationToken) =>
        await ReadAsync(["config", "--type=bool", "--get", key], cancellationToken).ConfigureAwait(false) switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };

    /// <returns>Null when git has no answer.</returns>
    private async Task<string?> ReadAsync(string[] arguments, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var answer = result.StandardOutput.Trim();
        return result.ExitCode == 0 && answer.Length > 0 ? answer : null;
    }

    private GitException Refused(string message) =>
        new(_runner.ExecutablePath, ["pull"], _repoPath, FatalExitCode, message);
}
