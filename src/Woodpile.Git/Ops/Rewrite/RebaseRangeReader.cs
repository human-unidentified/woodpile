using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Reads the commits that an interactive rebase can change: from HEAD down to the first merge.</summary>
public sealed class RebaseRangeReader
{
    public const string TooFewCommitsMessage = "An interactive rebase needs at least two commits after the last merge.";
    public const string MergeMessage = "There are merge commits between this commit and HEAD.";

    private const int DefaultCount = 10;
    private const int MaxLocalCount = 100;
    private const int FieldCount = 5;

    private readonly GitRunner _runner;

    public RebaseRangeReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>The commits from HEAD down to <paramref name="oldestSha"/>.</summary>
    /// <exception cref="InvalidOperationException">These commits cannot be rebased. The message says why.</exception>
    public async Task<RebaseRange> ReadDownToAsync(string repoPath, string oldestSha, CancellationToken cancellationToken = default)
    {
        var eligible = await _runner.RunAsync(
            repoPath,
            ["merge-base", "--is-ancestor", oldestSha, "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (eligible.ExitCode != 0)
        {
            throw new InvalidOperationException("Commit is not on the current branch.");
        }

        var newer = await ReadCommitsAsync(repoPath, [$"{oldestSha}..HEAD"], cancellationToken).ConfigureAwait(false);
        var oldest = await ReadCommitsAsync(repoPath, ["--max-count=1", oldestSha], cancellationToken).ConfigureAwait(false);
        List<RebaseCommit> commits = [.. newer, .. oldest];
        return commits.Any(commit => commit.Parents.Count > 1)
            ? throw new InvalidOperationException(MergeMessage)
            : await IsCutOffAsync(repoPath, commits, cancellationToken).ConfigureAwait(false)
            ? throw new InvalidOperationException(RebasePlanOps.ShallowMessage)
            : await CreateAsync(repoPath, commits, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The commits that no remote has, or the last ones when there are fewer than two.</summary>
    /// <exception cref="InvalidOperationException">There is nothing to rebase.</exception>
    public async Task<RebaseRange> ReadDefaultAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var local = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--count", $"--max-count={MaxLocalCount}", "HEAD", "--not", "--remotes", "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var count = int.Parse(local.StandardOutput.Trim(), CultureInfo.InvariantCulture);
        var commits = await ReadCommitsAsync(
            repoPath, [$"--max-count={(count < 2 ? DefaultCount : count)}", "HEAD"], cancellationToken).ConfigureAwait(false);
        var linear = commits.TakeWhile(commit => commit.Parents.Count <= 1).ToList();
        if (await IsCutOffAsync(repoPath, linear, cancellationToken).ConfigureAwait(false))
        {
            linear.RemoveAt(linear.Count - 1);
        }

        return await CreateAsync(repoPath, linear, cancellationToken).ConfigureAwait(false);
    }

    /// <returns>True when the oldest commit has no parent only because the clone is shallow.</returns>
    private async Task<bool> IsCutOffAsync(string repoPath, List<RebaseCommit> commits, CancellationToken cancellationToken) =>
        commits is [.., { Parents.Count: 0 }]
        && await new LastModifiedOps(_runner).IsShallowAsync(repoPath, cancellationToken).ConfigureAwait(false);

    private async Task<RebaseRange> CreateAsync(string repoPath, List<RebaseCommit> commits, CancellationToken cancellationToken)
    {
        if (commits.Count < 2)
        {
            throw new InvalidOperationException(TooFewCommitsMessage);
        }

        var published = commits.Count;
        var check = new PublishedCheck(_runner);
        // An older commit of a published one is published too.
        var local = 0;
        while (local < published)
        {
            var middle = (local + published) / 2;
            if (await check.IsPublishedAsync(repoPath, commits[middle].Sha, cancellationToken).ConfigureAwait(false))
            {
                published = middle;
            }
            else
            {
                local = middle + 1;
            }
        }

        return new RebaseRange(
            commits[^1].Parents.FirstOrDefault(),
            commits.Select((commit, index) => commit with { IsPublished = index >= published }).ToList());
    }

    private async Task<IReadOnlyList<RebaseCommit>> ReadCommitsAsync(string repoPath, string[] range, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["log", "-z", "--no-show-signature", "--topo-order", "--encoding=UTF-8", "--format=tformat:%H%x00%P%x00%an%x00%aI%x00%B", .. range, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\0')
            .Chunk(FieldCount)
            .Where(fields => fields.Length == FieldCount)
            .Select(fields => new RebaseCommit(
                fields[0],
                fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                fields[2],
                DateTimeOffset.Parse(fields[3], CultureInfo.InvariantCulture),
                fields[4].TrimEnd('\r', '\n')))
            .ToList();
    }
}
