using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class BranchOps
{
    private readonly GitRunner _runner;

    public BranchOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<bool> IsValidNameAsync(
        string repoPath,
        string branchName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return false;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["check-ref-format", "--branch", branchName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task CreateAsync(
        string repoPath,
        string branchName,
        string? startPoint = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureValidNameAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);

        var arguments = new List<string> { "branch", "--end-of-options", branchName };
        if (!string.IsNullOrWhiteSpace(startPoint))
        {
            arguments.Add(startPoint);
        }

        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task CreateAndCheckoutAsync(
        string repoPath,
        string branchName,
        string? startPoint = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureValidNameAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);

        var arguments = new List<string> { "switch", "--no-overwrite-ignore", "-c", branchName };
        if (!string.IsNullOrWhiteSpace(startPoint))
        {
            arguments.Add("--end-of-options");
            arguments.Add(startPoint);
        }

        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureValidNameAsync(
        string repoPath,
        string branchName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        var checkArguments = new List<string> { "check-ref-format", "--branch", branchName };
        var check = await _runner.RunAsync(
            repoPath,
            checkArguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (check.ExitCode != 0)
        {
            throw new GitException(
                _runner.ExecutablePath,
                checkArguments,
                repoPath,
                check.ExitCode,
                check.StandardError.Length > 0 ? check.StandardError : "Invalid branch name.");
        }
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
            ["switch", "--quiet", "--no-overwrite-ignore", "--end-of-options", branchName],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task CheckoutRemoteAsLocalAsync(
        string repoPath,
        string localBranchName,
        string remoteBranchName,
        bool track = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(localBranchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(localBranchName));
        }

        if (string.IsNullOrWhiteSpace(remoteBranchName))
        {
            throw new ArgumentException("Remote branch name is required.", nameof(remoteBranchName));
        }

        await EnsureValidNameAsync(repoPath, localBranchName, cancellationToken).ConfigureAwait(false);

        await _runner.RunAsync(
            repoPath,
            ["switch", "--no-overwrite-ignore", "-c", localBranchName, track ? "--track" : "--no-track", "--end-of-options", remoteBranchName],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameAsync(
        string repoPath,
        string oldName,
        string newName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureValidNameAsync(repoPath, newName, cancellationToken).ConfigureAwait(false);

        await _runner.RunAsync(
            repoPath,
            ["branch", "-m", "--end-of-options", oldName, newName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task TrackAsync(
        string repoPath,
        string branchName,
        string upstream,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        if (string.IsNullOrWhiteSpace(upstream))
        {
            throw new ArgumentException("Upstream branch name is required.", nameof(upstream));
        }

        await _runner.RunAsync(
            repoPath,
            ["branch", $"--set-upstream-to={upstream}", "--end-of-options", branchName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task UntrackAsync(
        string repoPath,
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        await _runner.RunAsync(
            repoPath,
            ["branch", "--unset-upstream", "--end-of-options", branchName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        string repoPath,
        string branchName,
        bool force = false,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var backup = force
            ? await BackUpBranchAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false)
            : null;
        try
        {
            await _runner.RunAsync(
                repoPath,
                ["branch", force ? "-D" : "-d", "--end-of-options", branchName],
                cancellationToken: backup is null ? cancellationToken : CancellationToken.None,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (GitException) when (backup is not null)
        {
            // The backup is extra only while the branch still holds the same commit.
            if (await ReadTipAsync(repoPath, branchName, CancellationToken.None).ConfigureAwait(false) == backup.Sha)
            {
                await new RewriteOps(_runner)
                    .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    private async Task<RewriteBackup?> BackUpBranchAsync(
        string repoPath,
        string branchName,
        CancellationToken cancellationToken)
    {
        var tip = await ReadTipAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);
        // Without a commit there is nothing to keep, and git reports the problem itself.
        return tip is null
            ? null
            : await new RewriteOps(_runner)
                .CreateRefBackupAsync(repoPath, BackupKind.Branch, tip, branchName, cancellationToken)
                .ConfigureAwait(false);
    }

    private async Task<string?> ReadTipAsync(string repoPath, string branchName, CancellationToken cancellationToken)
    {
        var tip = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "--quiet", $"refs/heads/{branchName}^{{commit}}"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return tip.ExitCode == 0 ? tip.StandardOutput.Trim() : null;
    }
}
