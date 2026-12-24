using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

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
        bool noVerify = false,
        bool signOff = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Commit message is required.", nameof(message));
        }

        var reader = new StoredMessageReader(_runner);
        var stored = amend
            ? await reader.ReadAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false)
            : await reader.ReadForNewCommitAsync(repoPath, message, cancellationToken).ConfigureAwait(false);
        if (CommitMessageRules.BlockedReason(stored, message) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        // An unchanged damaged message stays git's own copy. Only then: with i18n.commitEncoding set,
        // --no-edit would label a UTF-8 message with that encoding.
        var reuse = stored is { IsDamaged: true } && CommitMessageRules.IsUnchanged(stored, message);
        var arguments = reuse
            ? new List<string> { "commit", "--no-edit", amend ? "--cleanup=verbatim" : "--cleanup=strip" }
            : ["-c", "i18n.commitEncoding=UTF-8", "commit", "-F", "-"];
        var input = reuse ? null : message;
        if (amend)
        {
            // The default cleanup of -F would strip spaces from a message that the user did not change.
            if (!reuse && CommitMessageRules.IsUnchanged(stored!, message))
            {
                arguments.Add("--cleanup=verbatim");
                input = stored!.Text + "\n";
            }

            arguments.Add("--amend");
            await new RewriteOps(_runner)
                .CreateBackupAsync(repoPath, null, cancellationToken)
                .ConfigureAwait(false);
        }

        if (noVerify)
        {
            arguments.Add("--no-verify");
        }

        if (signOff)
        {
            arguments.Add("--signoff");
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { StandardInput = input },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<CommitIdentity> ReadIdentityAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var name = await ReadConfigAsync(repoPath, "user.name", cancellationToken).ConfigureAwait(false);
        var email = await ReadConfigAsync(repoPath, "user.email", cancellationToken).ConfigureAwait(false);
        return new CommitIdentity(name, email);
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

    public Task<bool> IsHeadOnRemoteAsync(
        string repoPath,
        CancellationToken cancellationToken = default) =>
        new PublishedCheck(_runner).IsPublishedAsync(repoPath, "HEAD", cancellationToken);

    /// <returns>Null when git cannot answer, for example because of one broken remote branch.</returns>
    public async Task<bool?> TryIsHeadOnRemoteAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        try
        {
            return await IsHeadOnRemoteAsync(repoPath, cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
        }
    }

    private async Task<string> ReadConfigAsync(string repoPath, string key, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--get", key],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : string.Empty;
    }
}
