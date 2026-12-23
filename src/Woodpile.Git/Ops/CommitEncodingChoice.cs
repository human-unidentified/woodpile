using System.Text;
using System.Text.Unicode;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Chooses the encoding for a git command that writes a commit with a message that Woodpile does not supply.
/// The result goes before the git command: it is empty, or it makes git run as UTF-8.
/// It is always empty when i18n.commitEncoding is not set.
/// </summary>
/// <remarks>Every method throws <see cref="InvalidOperationException"/> when both choices damage a message.</remarks>
internal sealed class CommitEncodingChoice
{
    private const string PreparedName = "The prepared message";

    // The author is a part of the commit too: git damages a raw author name in the same way.
    internal const string LogFormatWithAuthor = "--format=%H%x00%e%x00%an%n%B%x00";

    private static readonly string[] AsUtf8 = ["-c", "i18n.commitEncoding=UTF-8"];
    private static readonly string[] TodoCommands =
        ["pick", "p", "revert", "reword", "r", "edit", "e", "squash", "s", "fixup", "f", "merge", "m"];

    private readonly GitRunner _runner;

    public CommitEncodingChoice(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="range">The git log arguments that select the commits whose messages git copies.</param>
    public async Task<string[]> ForCommitsAsync(string repoPath, IReadOnlyList<string> range, CancellationToken cancellationToken)
    {
        var ownEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return ownEncoding is null
            ? []
            : Choose(await ReadMessagesAsync(repoPath, range, ownEncoding, cancellationToken).ConfigureAwait(false));
    }

    public async Task<string[]> ForMergeAsync(string repoPath, string branch, MergeMode mode, CancellationToken cancellationToken)
    {
        var ownEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (ownEncoding is null)
        {
            return [];
        }

        if (mode == MergeMode.Squash)
        {
            return await ForCommitsAsync(repoPath, [$"HEAD..{branch}"], cancellationToken).ConfigureAwait(false);
        }

        if (!await IsLogOnAsync(repoPath, cancellationToken).ConfigureAwait(false)
            || (mode != MergeMode.NoFastForward && await IsAncestorAsync(repoPath, "HEAD", branch, cancellationToken).ConfigureAwait(false)))
        {
            return AsUtf8;
        }

        var head = await ReadAsync(repoPath, ["symbolic-ref", "--short", "-q", "HEAD"], cancellationToken).ConfigureAwait(false);
        var (legacy, onlyOwnBytes) = await ReadRawMessagesAsync(repoPath, $"HEAD..{branch}", ownEncoding, cancellationToken).ConfigureAwait(false);
        if (legacy is null)
        {
            return AsUtf8;
        }

        // The list of subjects has the raw bytes, so only git as configured can keep them.
        // Then the branch names must be ASCII.
        return onlyOwnBytes && Ascii.IsValid(branch) && Ascii.IsValid(head.StandardOutput)
            ? []
            : throw new InvalidOperationException(CommitMessageRules.MixedEncodings(legacy));
    }

    /// <summary>
    /// The choice for a pull that creates commits. It fetches first when the choice needs the incoming commits,
    /// so that a refusal comes before any local change.
    /// </summary>
    public async Task<string[]> ForPullAsync(
        string repoPath,
        bool rebase,
        bool log,
        bool noFastForward,
        IReadOnlyList<string> fetchSource,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var ownEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (ownEncoding is null)
        {
            return [];
        }

        // Without a commit, a pull only checks out the fetched one.
        var headExists = (await ReadAsync(repoPath, ["rev-parse", "--verify", "-q", "HEAD"], cancellationToken).ConfigureAwait(false)).ExitCode == 0;
        if (!headExists)
        {
            return AsUtf8;
        }

        if (!rebase && !log && !await IsLogOnAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return AsUtf8;
        }

        await _runner.RunAsync(
            repoPath,
            ["fetch", "--progress", .. fetchSource],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (rebase)
        {
            return await ForCommitsAsync(repoPath, ["FETCH_HEAD..HEAD"], cancellationToken).ConfigureAwait(false);
        }

        if (!noFastForward && await IsAncestorAsync(repoPath, "HEAD", "FETCH_HEAD", cancellationToken).ConfigureAwait(false))
        {
            return AsUtf8;
        }

        var (legacy, _) = await ReadRawMessagesAsync(repoPath, "HEAD..FETCH_HEAD", ownEncoding, cancellationToken).ConfigureAwait(false);
        return legacy is not null
            ? throw new InvalidOperationException(CommitMessageRules.MixedEncodings(legacy))
            : AsUtf8;
    }

    /// <summary>
    /// The choice for a merge commit, "--continue" or "--skip". It reads the message that git prepared
    /// and the commits that the operation still has to write.
    /// </summary>
    public async Task<string[]> ForContinueAsync(string repoPath, bool skip, CancellationToken cancellationToken)
    {
        var ownEncoding = await ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (ownEncoding is null)
        {
            return [];
        }

        var gitDir = (await ReadAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();
        var remaining = await ReadTodoAsync(gitDir, cancellationToken).ConfigureAwait(false);
        var later = remaining.Count == 0
            ? null
            : await ReadMessagesAsync(repoPath, ["--no-walk", .. remaining], ownEncoding, cancellationToken).ConfigureAwait(false);
        var (raw, utf8) = skip
            ? (false, false)
            : await ReadPreparedAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);

        if (!raw && later?.LegacyCommit is null)
        {
            return AsUtf8;
        }

        if (utf8 || (raw && later?.BlockedReason is not null))
        {
            throw new InvalidOperationException(CommitMessageRules.MixedEncodings(later?.LegacyCommit ?? PreparedName));
        }

        return later is null ? [] : Choose(later);
    }

    private static string[] Choose(RewrittenMessages messages)
    {
        if (messages.LegacyCommit is null)
        {
            return AsUtf8;
        }

        return messages.BlockedReason is { } reason ? throw new InvalidOperationException(reason) : [];
    }

    // Raw: a line that is not UTF-8. Utf8: a line with UTF-8 text that is not ASCII.
    // Comment lines can name files in UTF-8 and git removes them.
    private async Task<(bool Raw, bool Utf8)> ReadPreparedAsync(string repoPath, string gitDir, CancellationToken cancellationToken)
    {
        var comment = Encoding.UTF8.GetBytes(await ReadCommentStringAsync(repoPath, cancellationToken).ConfigureAwait(false));
        var raw = false;
        var utf8 = false;
        string[] names = ["MERGE_MSG", "SQUASH_MSG", "rebase-merge/message", "rebase-merge/message-squash", "rebase-merge/message-fixup"];
        foreach (var name in names)
        {
            var path = Path.Combine(gitDir, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            foreach (var range in bytes.AsSpan().Split((byte)'\n'))
            {
                var line = bytes.AsSpan(range);
                if (line.StartsWith(comment) || Ascii.IsValid(line))
                {
                    continue;
                }

                if (Utf8.IsValid(line))
                {
                    utf8 = true;
                }
                else
                {
                    raw = true;
                }
            }
        }

        return (raw, utf8);
    }

    private static async Task<List<string>> ReadTodoAsync(string gitDir, CancellationToken cancellationToken)
    {
        var commits = new List<string>();
        foreach (var name in new[] { "rebase-merge/git-rebase-todo", "sequencer/todo" })
        {
            var path = Path.Combine(gitDir, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var isFirst = true;
            foreach (var line in await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2 || !TodoCommands.Contains(fields[0]))
                {
                    continue;
                }

                // The sequencer keeps the stopped commit as the first line. Its message is the prepared one.
                if (isFirst && name == "sequencer/todo")
                {
                    isFirst = false;
                    continue;
                }

                // "merge <label>" without -C names no commit: git writes a new message for it.
                if (fields[0] is "merge" or "m" && fields[1] is not ("-C" or "-c"))
                {
                    continue;
                }

                var commit = fields.Skip(1).FirstOrDefault(field => !field.StartsWith('-'));
                if (commit is not null)
                {
                    commits.Add(commit);
                }
            }
        }

        return commits;
    }

    private async Task<RewrittenMessages> ReadMessagesAsync(
        string repoPath,
        IReadOnlyList<string> range,
        string ownEncoding,
        CancellationToken cancellationToken)
    {
        using var log = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", LogFormatWithAuthor, .. range, "--"],
            log,
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        return RewrittenMessages.Read(log.ToArray(), ownEncoding);
    }

    // The list of merged subjects copies the stored bytes. "git log" converts a message with an encoding header.
    /// <returns>A commit whose stored message is not UTF-8, and whether every other one is ASCII or has own bytes.</returns>
    private async Task<(string? Legacy, bool OnlyOwnBytes)> ReadRawMessagesAsync(
        string repoPath,
        string range,
        string ownEncoding,
        CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["rev-list", "--header", range, "--"],
            output,
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        var bytes = output.ToArray();
        string? legacy = null;
        var onlyOwnBytes = true;
        foreach (var split in bytes.AsSpan().Split((byte)0))
        {
            var record = bytes.AsSpan(split);
            var headerEnd = record.IndexOf("\n\n"u8);
            if (headerEnd < 0 || Ascii.IsValid(record[(headerEnd + 2)..]))
            {
                continue;
            }

            var header = Encoding.Latin1.GetString(record[..headerEnd]);
            var encoding = header.Split('\n').FirstOrDefault(line => line.StartsWith("encoding ", StringComparison.Ordinal));
            if (Utf8.IsValid(record[(headerEnd + 2)..]))
            {
                onlyOwnBytes = false;
                continue;
            }

            legacy ??= header[..7];
            onlyOwnBytes &= encoding is null || RewrittenMessages.NormalizeEncoding(encoding["encoding ".Length..]) == ownEncoding;
        }

        return (legacy, onlyOwnBytes);
    }

    private Task<string?> ReadOwnEncodingAsync(string repoPath, CancellationToken cancellationToken) =>
        new StoredMessageReader(_runner).ReadOwnEncodingAsync(repoPath, cancellationToken);

    private async Task<bool> IsLogOnAsync(string repoPath, CancellationToken cancellationToken)
    {
        foreach (var key in new[] { "merge.log", "merge.summary" })
        {
            var result = await ReadAsync(repoPath, ["config", "--get", key], cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0 && result.StandardOutput.Trim() is not ("false" or "no" or "off" or "0"))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> IsAncestorAsync(string repoPath, string ancestor, string commit, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["merge-base", "--is-ancestor", ancestor, commit], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    private async Task<string> ReadCommentStringAsync(string repoPath, CancellationToken cancellationToken)
    {
        // The last of the two keys wins in git.
        var result = await ReadAsync(repoPath, ["config", "--get-regexp", "^core\\.comment(char|string)$"], cancellationToken).ConfigureAwait(false);
        var last = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.TrimEnd('\r');
        var value = last?[(last.IndexOf(' ') + 1)..];
        return value is null or "" or "auto" ? "#" : value;
    }

    private Task<GitResult> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
}
