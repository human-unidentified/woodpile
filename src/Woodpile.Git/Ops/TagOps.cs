using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class TagOps
{
    private readonly GitRunner _runner;

    public TagOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<bool> IsValidNameAsync(
        string repoPath,
        string tagName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["check-ref-format", "refs/tags/" + tagName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task CreateAsync(
        string repoPath,
        string tagName,
        string? sha = null,
        string? message = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            throw new ArgumentException("Tag name is required.", nameof(tagName));
        }

        var checkArguments = new List<string> { "check-ref-format", "refs/tags/" + tagName };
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
                check.StandardError.Length > 0 ? check.StandardError : "Invalid tag name.");
        }

        var arguments = new List<string> { "tag" };
        if (!string.IsNullOrWhiteSpace(message))
        {
            arguments.Add("-a");
            arguments.Add(tagName);
            arguments.Add("-m");
            arguments.Add(message.Trim());
        }
        else
        {
            arguments.Add(tagName);
        }

        if (!string.IsNullOrWhiteSpace(sha))
        {
            arguments.Add(sha.Trim());
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        string repoPath,
        string tagName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["tag", "-d", tagName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task PushAsync(
        string repoPath,
        string remote,
        string tagName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remote))
        {
            throw new ArgumentException("Remote name is required.", nameof(remote));
        }

        await _runner.RunAsync(
            repoPath,
            ["push", remote, "refs/tags/" + tagName],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task DeleteRemoteAsync(
        string repoPath,
        string remote,
        string tagName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remote))
        {
            throw new ArgumentException("Remote name is required.", nameof(remote));
        }

        await _runner.RunAsync(
            repoPath,
            ["push", remote, "--delete", "refs/tags/" + tagName],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }
}
