using System.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>The first half of a pull: the fetch and the checks of the fetched commits. It changes no file.</summary>
internal sealed class PullCheck
{
    private const string TemporaryBranch = "woodpile-pull";

    private readonly GitRunner _runner;

    public PullCheck(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="source">The remote and its branch, or null for the upstream of the current branch.</param>
    /// <param name="rebasing">True when git prepares a rebase: it reads the fork point then.</param>
    /// <param name="reflogAction">The name of the command in the reflog.</param>
    /// <param name="expectedUpstream">A commit that the fetched upstream must contain, or null.</param>
    /// <param name="confirmedLosses">The commits that a rebase may lose.</param>
    /// <exception cref="RebaseLossException">A rebase would lose other commits.</exception>
    /// <exception cref="UpstreamRewrittenException">A merge or a fast-forward would pull from a rewritten upstream.</exception>
    public async Task<FetchedPull> RunAsync(
        string repoPath,
        bool rebase,
        (string Remote, string Branch)? source,
        string? expectedUpstream,
        IReadOnlyList<string>? confirmedLosses,
        Action<string>? onOutput,
        bool rebasing,
        string reflogAction,
        CancellationToken cancellationToken)
    {
        var head = await ReadAsync(repoPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false);

        // git pull reads the fork point before its fetch, so it is read before this fetch too.
        var tracking = (rebase || rebasing) && await ReadAsync(repoPath, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false) is not null
            ? await ReadTrackingRefAsync(repoPath, source, cancellationToken).ConfigureAwait(false)
            : null;
        var forkPoint = tracking is null || head is null
            ? null
            : await ReadAsync(repoPath, ["merge-base", "--fork-point", tracking, "HEAD"], cancellationToken).ConfigureAwait(false);

        await FetchAsync(repoPath, source, reflogAction, onOutput, cancellationToken).ConfigureAwait(false);

        var fetched = await ReadFetchedAsync(repoPath, cancellationToken).ConfigureAwait(false);
        // git itself refuses to overwrite an ignored file in a branch with no commit.
        if (head is null)
        {
            return new FetchedPull(head, fetched, ForkPoint: null);
        }

        if (expectedUpstream is not null && fetched.Count > 0
            && !await ContainsAsync(repoPath, fetched[0], expectedUpstream, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The upstream was rewritten again. Fetch and pull again.");
        }

        if (forkPoint is not null && fetched.Count == 1
            && await ReadAsync(repoPath, ["merge-base", "--octopus", head, fetched[0], forkPoint], cancellationToken).ConfigureAwait(false) == forkPoint)
        {
            forkPoint = null;
        }

        // After the fetch, so a force push that this pull brings counts too.
        if (!rebase && fetched.Count == 1
            && await ReadRewriteAsync(repoPath, source, fetched[0], cancellationToken).ConfigureAwait(false) is { } rewrite)
        {
            throw new UpstreamRewrittenException(rewrite, await UpdatesRefsAsync(repoPath, cancellationToken).ConfigureAwait(false));
        }

        if (rebase && fetched.Count == 1)
        {
            var lost = await new UpstreamRewriteOps(_runner).ReadLostAsync(repoPath, fetched[0], forkPoint, cancellationToken).ConfigureAwait(false);
            if (lost.Any(commit => confirmedLosses?.Contains(commit.Sha) != true))
            {
                var name = UpstreamRewriteOps.ShortName(tracking ?? (source is { } from ? $"{from.Remote}/{from.Branch}" : "the upstream"));
                var updateRefs = await UpdatesRefsAsync(repoPath, cancellationToken).ConfigureAwait(false);
                throw new RebaseLossException(new RebaseLoss(name, fetched[0], lost, updateRefs));
            }
        }

        var check = new OverwriteCheck(_runner);
        var stashCheck = new StashLossCheck(_runner);
        foreach (var commit in fetched)
        {
            await (rebase
                ? stashCheck.ForRebaseAsync(repoPath, commit, pull: true, cancellationToken)
                : stashCheck.ForMergeAsync(repoPath, commit, pull: true, cancellationToken)).ConfigureAwait(false);
            await (rebase
                ? check.ForRebaseAsync(repoPath, commit, forkPoint, cancellationToken)
                : check.ForMergeAsync(repoPath, commit, cancellationToken)).ConfigureAwait(false);
            if (!rebase)
            {
                await new HiddenEditCheck(_runner).ForMergeAsync(repoPath, commit, cancellationToken).ConfigureAwait(false);
            }
        }

        return new FetchedPull(head, fetched, forkPoint);
    }

    private async Task<UpstreamRewriteInfo?> ReadRewriteAsync(
        string repoPath,
        (string Remote, string Branch)? source,
        string fetched,
        CancellationToken cancellationToken)
    {
        try
        {
            return await new UpstreamRewriteOps(_runner).ReadAsync(repoPath, source, fetched, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or FormatException or IOException or Win32Exception)
        {
            // The check only warns. The pull reports its own errors.
            return null;
        }
    }

    private async Task<bool> UpdatesRefsAsync(string repoPath, CancellationToken cancellationToken) =>
        await ReadAsync(repoPath, ["config", "--type=bool", "--get", "rebase.updateRefs"], cancellationToken).ConfigureAwait(false) == "true";

    // Without "--update-head-ok" git refuses a refspec of the config that writes into a checked-out branch. The second
    // try writes only the remote-tracking refs, and the merge after it moves the branch.
    private async Task FetchAsync(
        string repoPath,
        (string Remote, string Branch)? source,
        string reflogAction,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var options = new GitOptions
        {
            KillOnCancel = true,
            AdditionalEnvironment = new Dictionary<string, string> { ["GIT_REFLOG_ACTION"] = reflogAction },
        };
        string[] from = source is { } named ? ["--end-of-options", named.Remote, named.Branch] : [];
        try
        {
            await _runner.RunAsync(repoPath, ["fetch", "--progress", .. from], options, cancellationToken: cancellationToken, onOutput: onOutput)
                .ConfigureAwait(false);
        }
        catch (GitException error) when (error.StandardError.Contains("efusing to fetch into", StringComparison.Ordinal))
        {
            var refspecs = source is { } chosen
                ? [chosen.Remote, chosen.Branch]
                : await ReadUpstreamAsync(repoPath, cancellationToken).ConfigureAwait(false);
            if (refspecs is null)
            {
                throw;
            }

            await _runner.RunAsync(
                repoPath,
                ["fetch", "--progress", $"--refmap=+refs/heads/*:refs/remotes/{refspecs[0]}/*", "--end-of-options", .. refspecs],
                options,
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }
    }

    internal async Task<IReadOnlyList<string>> ReadFetchedAsync(string repoPath, CancellationToken cancellationToken)
    {
        var path = await ReadAsync(repoPath, ["rev-parse", "--git-path", "FETCH_HEAD"], cancellationToken).ConfigureAwait(false);

        // "<sha>" TAB "not-for-merge" or nothing TAB "<description>"
        return (await File.ReadAllLinesAsync(Path.GetFullPath(path!, repoPath), cancellationToken).ConfigureAwait(false))
            .Select(line => line.Split('\t'))
            .Where(fields => fields is [_, "", ..])
            .Select(fields => fields[0])
            .ToList();
    }

    /// <returns>The local ref that follows the source, or null without any.</returns>
    internal Task<string?> ReadTrackingRefAsync(
        string repoPath,
        (string Remote, string Branch)? source,
        CancellationToken cancellationToken)
    {
        // git maps a remote branch to its local copy only for the upstream of a branch, so a branch is made up here.
        string[] settings = source is { } named
            ? ["-c", $"branch.{TemporaryBranch}.remote={named.Remote}", "-c", $"branch.{TemporaryBranch}.merge=refs/heads/{named.Branch}"]
            : [];
        return ReadAsync(
            repoPath,
            [.. settings, "rev-parse", "--symbolic-full-name", "--verify", "--quiet", $"{(source is null ? "HEAD" : TemporaryBranch)}@{{upstream}}"],
            cancellationToken);
    }

    /// <returns>The remote and the branches that "git pull" merges, or null when the current branch has no upstream.</returns>
    private async Task<string[]?> ReadUpstreamAsync(string repoPath, CancellationToken cancellationToken)
    {
        if (await ReadAsync(repoPath, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false) is not { } branch
            || await ReadAsync(repoPath, ["config", "--get-all", $"branch.{branch}.merge"], cancellationToken).ConfigureAwait(false) is not { } merged)
        {
            return null;
        }

        var remote = await ReadAsync(repoPath, ["config", "--get", $"branch.{branch}.remote"], cancellationToken).ConfigureAwait(false);
        if (remote is null)
        {
            // As git: the only remote, else "origin".
            var remotes = (await ReadAsync(repoPath, ["remote"], cancellationToken).ConfigureAwait(false))?.Split('\n');
            remote = remotes is [var only] ? only.Trim() : "origin";
        }

        return [remote, .. merged.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    private async Task<bool> ContainsAsync(string repoPath, string commit, string ancestor, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["merge-base", "--is-ancestor", ancestor, commit],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    /// <returns>Null when git has no answer.</returns>
    private async Task<string?> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var answer = result.StandardOutput.Trim();
        return result.ExitCode == 0 && answer.Length > 0 ? answer : null;
    }
}
