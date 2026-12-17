using Woodpile.Core.Git;

namespace Woodpile.Core.Ops;

public sealed class BranchOps
{
    private readonly GitRunner _runner;

    public BranchOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task CreateAsync(
        string repoPath,
        string branchName,
        string? startPoint = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        var arguments = new List<string> { "branch", branchName };
        if (!string.IsNullOrWhiteSpace(startPoint))
        {
            arguments.Add(startPoint);
        }

        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task CheckoutAsync(
        string repoPath,
        string branchName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        await _runner.RunAsync(
            repoPath,
            ["checkout", "--quiet", branchName],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
