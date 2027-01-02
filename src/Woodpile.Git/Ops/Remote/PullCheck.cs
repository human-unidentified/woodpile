using System.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// "git pull" cannot stop between its fetch and its merge. So Woodpile fetches first, checks the fetched commit and
/// then runs "git pull", which fetches again.
/// </summary>
internal sealed class PullCheck
{
    private const string TemporaryBranch = "woodpile-pull";

    private readonly GitRunner _runner;

    public PullCheck(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="source">The remote and its branch, or null for the upstream of the current branch.</param>
    /// <param name="expectedUpstream">A commit that the fetched upstream must contain, or null.</param>
    /// <param name="confirmedLosses">The commits that a rebase may lose.</param>
    /// <exception cref="RebaseLossException">A rebase would lose other commits.</exception>
    /// <exception cref="UpstreamRewrittenException">A merge or a fast-forward would pull from a rewritten upstream.</exception>
    public async Task RunAsync(
        string repoPath,
        bool rebase,
        (string Remote, string Branch)? source,
        string? expectedUpstream,
        IReadOnlyList<string>? confirmedLosses,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        // git itself refuses to overwrite an ignored file in a branch with no commit.
        if (await ReadAsync(repoPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return;
        }

        string[] refspecs;
        if (source is { } named)
        {
            refspecs = [named.Remote, named.Branch];
        }
        else if (await ReadUpstreamAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } upstream)
        {
            refspecs = upstream;
        }
        else
        {
            // "git pull" refuses and says why.
            return;
        }

        // git pull reads the fork point before its fetch, so it is read before this fetch too.
        var tracking = rebase && await ReadAsync(repoPath, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false) is not null
            ? await ReadTrackingRefAsync(repoPath, source, cancellationToken).ConfigureAwait(false)
            : null;
        var forkPoint = tracking is null
            ? null
            : await ReadAsync(repoPath, ["merge-base", "--fork-point", tracking, "HEAD"], cancellationToken).ConfigureAwait(false);

        try
        {
            await FetchAsync(repoPath, refspecs, onOutput, cancellationToken).ConfigureAwait(false);
        }
        catch (GitException error) when (source is null && error.StandardError.Contains("couldn't find remote ref", StringComparison.Ordinal))
        {
            // A branch to merge is gone on the remote. "git pull" goes on with the others.
            var left = await ReadExistingAsync(repoPath, refspecs, cancellationToken).ConfigureAwait(false);
            if (left.Length == refspecs.Length)
            {
                throw;
            }

            if (left.Length == 1)
            {
                // Only the remote is left, and "git pull" says why it cannot go on.
                return;
            }

            await FetchAsync(repoPath, left, onOutput, cancellationToken).ConfigureAwait(false);
        }

        var fetched = await ReadFetchedAsync(repoPath, cancellationToken).ConfigureAwait(false);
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
                var name = UpstreamRewriteOps.ShortName(tracking ?? $"{refspecs[0]}/{refspecs[1]}");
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

    // With an empty --refmap the fetch writes only FETCH_HEAD. A refspec of the config can write into a local branch,
    // the checked-out one too, and only the fetch of "git pull" can do that.
    private Task FetchAsync(string repoPath, string[] refspecs, Action<string>? onOutput, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            ["fetch", "--progress", "--no-recurse-submodules", "--refmap=", "--end-of-options", .. refspecs],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken,
            onOutput: onOutput);

    /// <returns>The remote and those of its branches to merge that it still has.</returns>
    private async Task<string[]> ReadExistingAsync(string repoPath, string[] refspecs, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-remote", "--end-of-options", refspecs[0]],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<sha>" TAB "<ref>"
        var names = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\t')[^1])
            .ToList();
        return [refspecs[0], .. refspecs[1..].Where(merged => names.Any(name => name == merged || name.EndsWith($"/{merged}", StringComparison.Ordinal)))];
    }

    private async Task<List<string>> ReadFetchedAsync(string repoPath, CancellationToken cancellationToken)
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
