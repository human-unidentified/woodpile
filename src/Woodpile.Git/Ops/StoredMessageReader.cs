using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class StoredMessageReader
{
    private readonly GitRunner _runner;

    public StoredMessageReader(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<StoredMessage> ReadAsync(string repoPath, string revision, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%B", revision],
            cancellationToken).ConfigureAwait(false);
        var message = new StoredMessage(result.StandardOutput.TrimEnd('\r', '\n'), GitKeepsBytes: true);
        return message.IsDamaged
            ? message with { GitKeepsBytes = await HasOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false) }
            : message;
    }

    /// <summary>The source of a new commit's message: the text that git prepared, or a damaged text copied from HEAD.</summary>
    public async Task<StoredMessage?> ReadForNewCommitAsync(string repoPath, string text, CancellationToken cancellationToken = default)
    {
        if (!text.Contains('\uFFFD'))
        {
            return null;
        }

        var gitDir = (await RunAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();
        var pending = await MergeOps.ReadPendingMessageAsync(gitDir, cancellationToken).ConfigureAwait(false);
        if (pending is not null && pending.Contains('\uFFFD'))
        {
            return new StoredMessage(pending, await HasOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false));
        }

        var head = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (head.ExitCode != 0)
        {
            return null;
        }

        // Git has no message to reuse for this commit, so a copy of the damaged HEAD message is never written.
        var copied = await ReadAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false);
        return CommitMessageRules.IsUnchanged(copied, text) ? copied with { GitKeepsBytes = false } : null;
    }

    /// <summary>
    /// True when i18n.commitEncoding is not UTF-8. Git then copies message bytes. Otherwise it converts
    /// bytes that are not UTF-8 on every commit that it writes, also with --no-edit and in a rebase.
    /// </summary>
    public async Task<bool> HasOwnEncodingAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--get", "i18n.commitEncoding"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var encoding = result.StandardOutput.Trim();
        return result.ExitCode == 0
            && encoding.Length > 0
            && !encoding.Replace("-", "", StringComparison.Ordinal).Equals("utf8", StringComparison.OrdinalIgnoreCase);
    }

    private Task<GitResult> RunAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(repoPath, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken);
}
