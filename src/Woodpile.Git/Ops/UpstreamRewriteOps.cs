using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds a rewritten upstream of the current branch in the refs of the last fetch. It does not fetch.</summary>
public sealed class UpstreamRewriteOps
{
    private readonly GitRunner _runner;

    public UpstreamRewriteOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="source">The remote and its branch, or null for the upstream of the current branch.</param>
    /// <returns>Null when the source is not a rewritten upstream of the current branch.</returns>
    public async Task<UpstreamRewriteInfo?> ReadAsync(
        string repoPath,
        (string Remote, string Branch)? source,
        CancellationToken cancellationToken = default)
    {
        var head = await ReadLineAsync(repoPath, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false);
        if (head is null)
        {
            return null;
        }

        var fields = (await ReadLineAsync(repoPath, ["for-each-ref", "--format=%(upstream)%1f%(upstream:track)", head], cancellationToken).ConfigureAwait(false))?
            .Split('\x1f');
        if (fields is not [{ Length: > 0 } upstream, var track] || track == "[gone]")
        {
            return null;
        }

        // A patch that another branch also has does not say that this branch was rewritten.
        if (source is not null
            && await new PullCheck(_runner).ReadTrackingRefAsync(repoPath, source, cancellationToken).ConfigureAwait(false) != upstream)
        {
            return null;
        }

        // One commit for all reads and for the check of the pull. A fetch can move the ref at any time.
        var upstreamSha = await ReadLineAsync(repoPath, ["rev-parse", "--verify", "--quiet", $"{upstream}^{{commit}}"], cancellationToken).ConfigureAwait(false);
        if (upstreamSha is null)
        {
            return null;
        }

        var range = $"{upstreamSha}...HEAD";
        var counts = (await ReadLineAsync(repoPath, ["rev-list", "--left-right", "--count", range, "--"], cancellationToken).ConfigureAwait(false))?
            .Split('\t');
        if (counts is not [var left, var right]
            || !int.TryParse(left, out var behind) || !int.TryParse(right, out var ahead)
            || behind == 0 || ahead == 0)
        {
            return null;
        }

        // The upstream had the commits up to the fork point and lost them. Equal patches alone also come from a reword
        // in this repository or from a cherry-pick on the upstream. It needs the ref name, because it reads its reflog.
        var forkPoint = await ReadLineAsync(repoPath, ["merge-base", "--fork-point", upstream, "HEAD"], cancellationToken).ConfigureAwait(false);
        if (forkPoint is null)
        {
            return null;
        }

        // "git pull --rebase" replays only the commits after the fork point, so it drops these.
        var belowForkPoint = (await ReadAsync(repoPath, ["rev-list", $"{upstreamSha}..{forkPoint}", "--"], cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
        if (belowForkPoint.Count == 0)
        {
            return null;
        }

        var local = new List<(BranchCompareMarker Marker, Commit Commit)>();
        string[] log =
        [
            "log", "--no-show-signature", "--encoding=UTF-8", "--right-only", "--cherry-mark", "--date-order", "-z",
            "--format=%m%x1f%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s", range, "--",
        ];
        await foreach (var record in _runner.StreamAsync(repoPath, log, '\0', new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false))
        {
            if (record.Length > 0)
            {
                local.Add(BranchCompareParser.ParseRecord(record));
            }
        }

        var equivalent = local.Count(entry => entry.Marker == BranchCompareMarker.Equivalent);
        if (equivalent == 0)
        {
            return null;
        }

        var keepsMerges = await KeepsMergesAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var removed = local
            .Where(entry => entry.Marker != BranchCompareMarker.Equivalent
                && (belowForkPoint.Contains(entry.Commit.Sha) || (entry.Commit.Parents.Count > 1 && !keepsMerges)))
            .Select(entry => entry.Commit)
            .ToList();
        var name = upstream;
        foreach (var prefix in new[] { "refs/remotes/", "refs/heads/" })
        {
            if (upstream.StartsWith(prefix, StringComparison.Ordinal))
            {
                name = upstream[prefix.Length..];
            }
        }

        return new UpstreamRewriteInfo(name, upstreamSha, ahead, behind, equivalent, removed);
    }

    // "git pull --rebase" makes merge commits again only with this setting.
    private async Task<bool> KeepsMergesAsync(string repoPath, CancellationToken cancellationToken) =>
        GitVersionRequirement.SupportsRebaseMergesSetting(_runner.Version)
        && await ReadLineAsync(repoPath, ["config", "--get", "rebase.rebaseMerges"], cancellationToken).ConfigureAwait(false)
            is "true" or "yes" or "on" or "1" or "rebase-cousins" or "no-rebase-cousins";

    private async Task<string> ReadAsync(string repoPath, string[] arguments, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <returns>Null when git has no answer.</returns>
    private async Task<string?> ReadLineAsync(string repoPath, string[] arguments, CancellationToken cancellationToken)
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
