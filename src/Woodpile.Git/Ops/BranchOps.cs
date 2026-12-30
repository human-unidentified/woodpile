using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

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
        if (force)
        {
            await ForceDeleteAsync(repoPath, branchName, onOutput, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(
            repoPath,
            ["branch", "-d", "--end-of-options", branchName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    // "git branch -D" takes no expected commit, so it can delete a commit that another process added after the backup.
    private async Task ForceDeleteAsync(
        string repoPath,
        string branchName,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var tip = await ReadTipAsync(repoPath, branchName, "^{commit}", cancellationToken).ConfigureAwait(false);
        // A branch whose commit is missing has nothing to back up, but it can still be deleted.
        var expected = tip ?? await ReadTipAsync(repoPath, branchName, string.Empty, cancellationToken).ConfigureAwait(false);
        if (expected is null)
        {
            // Git reports the problem. "-d" keeps a branch that appears now with unmerged commits.
            await DeleteAsync(repoPath, branchName, force: false, onOutput, cancellationToken).ConfigureAwait(false);
            return;
        }

        var backup = tip is null
            ? null
            : await new RewriteOps(_runner)
                .CreateRefBackupAsync(repoPath, BackupKind.Branch, tip, branchName, cancellationToken)
                .ConfigureAwait(false);
        var deleteToken = backup is null ? cancellationToken : CancellationToken.None;
        try
        {
            await ThrowIfInUseAsync(repoPath, branchName, deleteToken).ConfigureAwait(false);
            await _runner.RunAsync(
                repoPath,
                ["update-ref", "--no-deref", "-d", $"refs/heads/{branchName}", expected],
                cancellationToken: deleteToken,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (Exception exception) when (backup is not null)
        {
            var current = await ReadTipAsync(repoPath, branchName, "^{commit}", CancellationToken.None).ConfigureAwait(false);
            // The backup is extra only while the branch still holds the same commit.
            if (current == backup.Sha)
            {
                await new RewriteOps(_runner)
                    .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else if (current is not null)
            {
                throw new InvalidOperationException(
                    $"Branch '{branchName}' changed and was not deleted. Refresh and try again.", exception);
            }

            throw;
        }

        onOutput?.Invoke($"Deleted branch {branchName} (was {ShaText.ShortSha(expected)}).");
        await RemoveConfigAsync(repoPath, branchName, onOutput).ConfigureAwait(false);
    }

    private async Task ThrowIfInUseAsync(string repoPath, string branchName, CancellationToken cancellationToken)
    {
        if (await new BranchUseReader(_runner).FindWorktreeAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false)
            is { } worktree)
        {
            throw new GitException(
                _runner.ExecutablePath,
                ["branch", "-D", "--end-of-options", branchName],
                repoPath,
                1,
                $"error: cannot delete branch '{branchName}' used by worktree at '{worktree}'");
        }
    }

    private async Task RemoveConfigAsync(string repoPath, string branchName, Action<string>? onOutput)
    {
        const int noSuchSection = 128;
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--local", "--remove-section", $"branch.{branchName}"],
            new GitOptions { ThrowOnError = false, NormalExitCode = noSuchSection },
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
        if (result.ExitCode is not (0 or noSuchSection))
        {
            onOutput?.Invoke($"warning: the settings of the branch were not removed: {result.StandardError.Trim()}");
        }
    }

    private async Task<string?> ReadTipAsync(string repoPath, string branchName, string peel, CancellationToken cancellationToken)
    {
        var tip = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "--quiet", $"refs/heads/{branchName}{peel}"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return tip.ExitCode == 0 ? tip.StandardOutput.Trim() : null;
    }
}
