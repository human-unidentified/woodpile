using System.Text;
using System.Text.Unicode;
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
        using var output = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%h%x00%B", revision],
            output,
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        var bytes = output.ToArray();
        var separator = Array.IndexOf(bytes, (byte)0);
        var body = bytes.AsSpan(separator + 1);
        var message = new StoredMessage(
            Encoding.UTF8.GetString(body).TrimEnd('\r', '\n'),
            IsDamaged: !Utf8.IsValid(body),
            Commit: Encoding.ASCII.GetString(bytes, 0, separator));
        return message.IsDamaged
            ? message with { HasOwnEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false) is not null }
            : message;
    }

    /// <returns>The message that git prepared for the next commit when it is damaged, otherwise null.</returns>
    public async Task<StoredMessage?> ReadPendingAsync(string repoPath, string gitDir, CancellationToken cancellationToken = default)
    {
        if (await MergeOps.ReadPendingAsync(gitDir, cancellationToken).ConfigureAwait(false) is not { IsUtf8: false } pending)
        {
            return null;
        }

        var ownEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return new StoredMessage(pending.Text, IsDamaged: true, HasOwnEncoding: ownEncoding is not null);
    }

    /// <summary>The damaged source of a new commit's message: the text that git prepared, or a copy of HEAD's.</summary>
    public async Task<StoredMessage?> ReadForNewCommitAsync(string repoPath, string text, CancellationToken cancellationToken = default)
    {
        if (!text.Contains('\uFFFD'))
        {
            return null;
        }

        var gitDir = (await RunAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();
        if (await ReadPendingAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false) is { } pending)
        {
            return pending;
        }

        var head = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (head.ExitCode != 0)
        {
            return null;
        }

        // Git has no message to reuse for this commit, so a copy of the damaged HEAD message is never written.
        var copied = await ReadAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false);
        return copied.IsDamaged && CommitMessageRules.IsUnchanged(copied, text) ? copied with { IsCopy = true } : null;
    }

    /// <returns>i18n.commitEncoding as git uses it, or null when it is not set or is UTF-8.</returns>
    public async Task<string?> ReadOwnEncodingAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--get", "i18n.commitEncoding"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? RewrittenMessages.NormalizeEncoding(result.StandardOutput) : null;
    }

    private Task<GitResult> RunAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(repoPath, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken);
}
