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
        // check-ref-format accepts a leading dash, but git tag refuses it.
        if (string.IsNullOrWhiteSpace(tagName) || tagName.StartsWith('-'))
        {
            return false;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["check-ref-format", "refs/tags/" + tagName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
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
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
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
            arguments.Add("-m");
            arguments.Add(message.Trim());
        }

        arguments.Add("--end-of-options");
        arguments.Add(tagName);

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
            ["tag", "-d", "--end-of-options", tagName],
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
            ["push", "--end-of-options", remote, "refs/tags/" + tagName],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <returns>The object of the ref: for an annotated tag it is the tag object, not the commit. Null without the tag.</returns>
    public async Task<string?> ReadIdAsync(
        string repoPath,
        string tagName,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "--quiet", "refs/tags/" + tagName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public async Task DeleteRemoteAsync(
        string repoPath,
        string remote,
        string tagName,
        string expectedId,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remote))
        {
            throw new ArgumentException("Remote name is required.", nameof(remote));
        }

        await RemoteRefDelete.RunAsync(
            _runner,
            repoPath,
            remote,
            "refs/tags/" + tagName,
            expectedId,
            $"The tag '{tagName}' on {remote} is not the same as your local tag, or it is not there. Woodpile did not delete it. Your local tag is kept. Fetch with all tags first, then check the tag. To delete only the local tag, clear 'Also delete on {remote}'.",
            "Your local tag is kept.",
            onOutput,
            cancellationToken).ConfigureAwait(false);
    }
}
