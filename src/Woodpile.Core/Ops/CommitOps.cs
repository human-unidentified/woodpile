using Woodpile.Core.Git;

namespace Woodpile.Core.Ops;

public sealed class CommitOps
{
    private readonly GitRunner _runner;

    public CommitOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task CommitAsync(
        string repoPath,
        string message,
        bool amend = false,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Commit message is required.", nameof(message));
        }

        var arguments = new List<string> { "commit" };
        if (amend)
        {
            arguments.Add("--amend");
            await new RewriteOps(_runner)
                .CreateBackupAsync(repoPath, null, cancellationToken)
                .ConfigureAwait(false);
        }

        arguments.Add("-F");
        arguments.Add("-");
        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { StandardInput = message },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<string> ReadLastCommitMessageAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%B", "HEAD"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.TrimEnd('\r', '\n');
    }

    public async Task<bool> IsHeadOnRemoteAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _runner.RunAsync(
                repoPath,
                ["branch", "-r", "--contains", "HEAD"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StandardOutput);
        }
        catch (GitException)
        {
            return false;
        }
    }
}
