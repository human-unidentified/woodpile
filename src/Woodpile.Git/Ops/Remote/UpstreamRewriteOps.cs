using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds what a pull loses after a rewrite of the upstream. It does not fetch.</summary>
public sealed class UpstreamRewriteOps
{
    private readonly GitRunner _runner;

    public UpstreamRewriteOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="source">The remote and its branch, or null for the upstream of the current branch.</param>
    /// <param name="fetched">The fetched commit of the upstream, or null for the commit of the last fetch.</param>
    /// <returns>Null when the source is not a rewritten upstream of the current branch.</returns>
    public async Task<UpstreamRewriteInfo?> ReadAsync(
        string repoPath,
        (string Remote, string Branch)? source,
        string? fetched = null,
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
        var upstreamSha = fetched ?? await ReadLineAsync(repoPath, ["rev-parse", "--verify", "--quiet", $"{upstream}^{{commit}}"], cancellationToken).ConfigureAwait(false);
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
        var belowForkPoint = await ReadShasAsync(repoPath, [$"{upstreamSha}..{forkPoint}"], cancellationToken).ConfigureAwait(false);
        if (belowForkPoint.Count == 0)
        {
            return null;
        }

        var local = await ReadLocalAsync(repoPath, upstreamSha, cancellationToken).ConfigureAwait(false);
        var equivalent = local.Count(entry => entry.Marker == BranchCompareMarker.Equivalent);
        if (equivalent == 0)
        {
            return null;
        }

        var keepsMerges = await KeepsMergesAsync(repoPath, cancellationToken).ConfigureAwait(false);
        // With rebaseMerges, a merge with changes of its own is still lost. The pull must not ask a second time for it.
        var lost = (await ReadLostAsync(repoPath, upstreamSha, forkPoint, cancellationToken).ConfigureAwait(false))
            .Select(commit => commit.Sha)
            .ToHashSet(StringComparer.Ordinal);
        var removed = local
            .Where(entry => entry.Marker != BranchCompareMarker.Equivalent
                && (lost.Contains(entry.Commit.Sha)
                    || belowForkPoint.Contains(entry.Commit.Sha)
                    || (entry.Commit.Parents.Count > 1 && !keepsMerges)))
            .Select(entry => entry.Commit)
            .ToList();
        return new UpstreamRewriteInfo(ShortName(upstream), upstreamSha, ahead, behind, equivalent, removed);
    }

    /// <summary>
    /// The commits of the current branch whose changes "git pull --rebase" loses: the commits below the fork point whose
    /// patch the upstream does not have, and the merge commits with changes of their own. Another ref with such a commit
    /// does not count, because the rebase or the fetch of the pull can move it.
    /// </summary>
    /// <param name="upstreamSha">The fetched upstream commit.</param>
    /// <param name="forkPoint">The fork point that the pull uses, or null when it replays all commits.</param>
    internal async Task<IReadOnlyList<Commit>> ReadLostAsync(
        string repoPath,
        string upstreamSha,
        string? forkPoint,
        CancellationToken cancellationToken)
    {
        var dropped = forkPoint is null
            ? []
            : await ReadShasAsync(repoPath, [$"{upstreamSha}..{forkPoint}"], cancellationToken).ConfigureAwait(false);
        if (dropped.Count == 0)
        {
            var merges = await ReadShasAsync(repoPath, ["--merges", $"{upstreamSha}..HEAD"], cancellationToken).ConfigureAwait(false);

            // With rebaseMerges, git keeps the commits as they are when the branch already has the upstream.
            if (merges.Count == 0
                || (await KeepsMergesAsync(repoPath, cancellationToken).ConfigureAwait(false)
                    && await ReadLineAsync(repoPath, ["merge-base", upstreamSha, "HEAD"], cancellationToken).ConfigureAwait(false) == upstreamSha))
            {
                return [];
            }
        }

        var remerged = GitVersionRequirement.SupportsMergeTree(_runner.Version)
            ? await ReadRemergedAsync(repoPath, upstreamSha, cancellationToken).ConfigureAwait(false)
            : null;
        var lost = new List<Commit>();
        foreach (var (marker, commit) in await ReadLocalAsync(repoPath, upstreamSha, cancellationToken).ConfigureAwait(false))
        {
            // A rebase makes no merge again as it was, so a merge counts also above the fork point.
            if (marker != BranchCompareMarker.Equivalent
                && (commit.Parents.Count > 1
                    ? await LosesChangesAsync(repoPath, commit, dropped.Contains(commit.Sha), remerged, cancellationToken).ConfigureAwait(false)
                    : dropped.Contains(commit.Sha)))
            {
                lost.Add(commit);
            }
        }

        return lost;
    }

    internal static string ShortName(string refName)
    {
        foreach (var prefix in new[] { "refs/remotes/", "refs/heads/" })
        {
            if (refName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return refName[prefix.Length..];
            }
        }

        return refName;
    }

    private async Task<bool> LosesChangesAsync(
        string repoPath,
        Commit merge,
        bool dropped,
        HashSet<string>? remerged,
        CancellationToken cancellationToken)
    {
        if (remerged is not null && merge.Parents.Count == 2)
        {
            // Nothing replays a dropped merge, so its conflict resolutions are lost too.
            return remerged.Contains(merge.Sha)
                && (dropped || await HasOwnChangesAsync(repoPath, merge, cancellationToken).ConfigureAwait(false));
        }

        // Without that list no resolution of a dropped merge shows for sure, so the merge counts.
        return dropped || await HasOwnChangesAsync(repoPath, merge, cancellationToken).ConfigureAwait(false);
    }

    // One command for all merges, so a merge that git makes by itself needs no more commands.
    /// <returns>The merge commits that differ from the automatic merge or had a conflict.</returns>
    private async Task<HashSet<string>> ReadRemergedAsync(string repoPath, string upstreamSha, CancellationToken cancellationToken)
    {
        var remerged = new HashSet<string>(StringComparer.Ordinal);
        string[] log =
        [
            "log", "--no-show-signature", "--merges", "--remerge-diff", "--ignore-submodules=none", "--no-ext-diff", "--no-textconv",
            "--format=%x00%H", $"{upstreamSha}..HEAD", "--",
        ];
        await foreach (var record in _runner.StreamAsync(repoPath, log, '\0', new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false))
        {
            // The id and then the diff.
            var end = record.IndexOf('\n');
            if (end > 0 && !record.AsSpan(end).IsWhiteSpace())
            {
                remerged.Add(record[..end]);
            }
        }

        return remerged;
    }

    // A rebase does not keep what a merge commit has on top of the automatic merge, for example a manual edit.
    private async Task<bool> HasOwnChangesAsync(string repoPath, Commit merge, CancellationToken cancellationToken)
    {
        if (merge.Parents.Count != 2 || !GitVersionRequirement.SupportsMergeTree(_runner.Version))
        {
            var combined = await ReadAsync(repoPath, ["diff-tree", "--cc", "--no-commit-id", "--ignore-submodules=none", merge.Sha, "--"], cancellationToken).ConfigureAwait(false);
            return combined.Trim().Length > 0;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["merge-tree", "--write-tree", "--allow-unrelated-histories", "--name-only", "-z", merge.Parents[0], merge.Parents[1]],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode is not (0 or 1))
        {
            return true;
        }

        // The tree, the files with a conflict, an empty field and then the messages. A conflict stops the rebase, so the
        // user sees it.
        var fields = result.StandardOutput.Split('\0');
        var conflicts = fields.Skip(1).TakeWhile(field => field.Length > 0).ToHashSet(StringComparer.Ordinal);
        var changed = await ReadAsync(
            repoPath,
            ["diff-tree", "-r", "-z", "--name-only", "--no-renames", "--ignore-submodules=none", fields[0], merge.Sha, "--"],
            cancellationToken).ConfigureAwait(false);
        return changed.Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(path => !conflicts.Contains(path));
    }

    /// <returns>The commits that only the current branch has.</returns>
    private async Task<List<(BranchCompareMarker Marker, Commit Commit)>> ReadLocalAsync(
        string repoPath,
        string upstreamSha,
        CancellationToken cancellationToken)
    {
        var local = new List<(BranchCompareMarker Marker, Commit Commit)>();
        string[] log =
        [
            "log", "--no-show-signature", "--encoding=UTF-8", "--right-only", "--cherry-mark", "--date-order", "-z",
            "--format=%m%x1f%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s", $"{upstreamSha}...HEAD", "--",
        ];
        await foreach (var record in _runner.StreamAsync(repoPath, log, '\0', new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false))
        {
            if (record.Length > 0)
            {
                local.Add(BranchCompareParser.ParseRecord(record));
            }
        }

        return local;
    }

    private async Task<HashSet<string>> ReadShasAsync(string repoPath, string[] arguments, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["rev-list", .. arguments, "--"], cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);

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
