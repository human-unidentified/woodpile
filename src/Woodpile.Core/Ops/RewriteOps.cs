using Woodpile.Core.Git;
using Woodpile.Core.Model;

namespace Woodpile.Core.Ops;

public sealed class RewriteOps
{
    private readonly GitRunner _runner;

    public RewriteOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<RewriteEligibility> CheckEligibilityAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return new RewriteEligibility(false, "No commit selected.", false);
        }

        var ancestor = await _runner.RunAsync(
            repoPath,
            ["merge-base", "--is-ancestor", sha, "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
        if (ancestor.ExitCode != 0)
        {
            return new RewriteEligibility(false, "Commit is not on the current branch.", false);
        }

        var parentCount = await ReadParentCountAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        var isRoot = parentCount == 0;
        if (parentCount > 1)
        {
            return new RewriteEligibility(false, "Merge commits cannot be rewritten.", isRoot);
        }

        var remote = await _runner.RunAsync(
            repoPath,
            ["branch", "-r", "--contains", sha],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
        if (remote.ExitCode == 0 && remote.StandardOutput.Trim().Length > 0)
        {
            return new RewriteEligibility(false, "Commit is already published to a remote.", isRoot);
        }

        var merges = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--merges", $"{sha}..HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
        if (merges.ExitCode != 0)
        {
            return new RewriteEligibility(false, "Cannot inspect commits between this commit and HEAD.", isRoot);
        }

        if (merges.StandardOutput.Trim().Length > 0)
        {
            return new RewriteEligibility(false, "There are merge commits between this commit and HEAD.", isRoot);
        }

        return new RewriteEligibility(true, null, isRoot);
    }

    private async Task<int> ReadParentCountAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--parents", "-n", "1", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        var line = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(line))
        {
            return 0;
        }

        return line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length - 1;
    }
}
