using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Chooses the encoding for a git command that writes a commit with a message that Woodpile does not supply.
/// The result goes before the git command. It is empty (git runs as configured) unless that is proven to
/// damage a text, and then it makes git run as UTF-8.
/// </summary>
/// <remarks>Every method throws <see cref="InvalidOperationException"/> when both choices damage a text.</remarks>
internal sealed class CommitEncodingChoice
{
    private const int DefaultLogLimit = 20;

    private static readonly string[] AsUtf8 = ["-c", "i18n.commitEncoding=UTF-8"];
    private static readonly string[] TodoCommands =
        ["pick", "p", "revert", "reword", "r", "edit", "e", "squash", "s", "fixup", "f", "merge", "m"];

    private readonly GitRunner _runner;

    public CommitEncodingChoice(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="ranges">Each is the git rev-list arguments that select commits which git writes again.</param>
    public async Task<string[]> ForCommitsAsync(string repoPath, IReadOnlyList<string[]> ranges, CancellationToken cancellationToken)
    {
        var encoding = await ReadCommitEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return encoding is null
            ? []
            : Choose(await ReadRangesAsync(repoPath, ranges, new CommitEncodingCheck(encoding), cancellationToken).ConfigureAwait(false));
    }

    public async Task<string[]> ForRebaseAsync(string repoPath, string upstream, CancellationToken cancellationToken) =>
        // The apply backend passes messages through patch files. It is not checked, so it runs as configured.
        await UsesApplyBackendAsync(repoPath, cancellationToken).ConfigureAwait(false)
            ? []
            : await ForCommitsAsync(repoPath, [[$"{upstream}..HEAD"]], cancellationToken).ConfigureAwait(false);

    public async Task<string[]> ForMergeAsync(string repoPath, string branch, MergeMode mode, CancellationToken cancellationToken)
    {
        var encoding = await ReadCommitEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (encoding is null || !await ExistsAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var check = new CommitEncodingCheck(encoding);
        if (mode == MergeMode.Squash)
        {
            return await ForSquashAsync(repoPath, branch, encoding, check, cancellationToken).ConfigureAwait(false);
        }

        var current = await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        List<CommitText> texts = [Name(branch), Name(current)];
        var limit = await ReadLogLimitAsync(repoPath, current, cancellationToken).ConfigureAwait(false);
        if (limit > 0)
        {
            var range = new[] { "--no-merges", "-n", limit.ToString(CultureInfo.InvariantCulture), $"HEAD..{branch}" };
            foreach (var commit in await ReadObjectsAsync(repoPath, await ListAsync(repoPath, range, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false))
            {
                // The list of merged commits copies the stored bytes of each subject.
                texts.Add(CommitEncodingCheck.AsIs(commit.Subject(), commit.Name));
            }
        }

        // A fast-forward writes no commit, so it is not refused.
        if (mode != MergeMode.NoFastForward
            && texts.Exists(text => !text.SafeAsUtf8)
            && await IsAncestorAsync(repoPath, "HEAD", branch, cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        return Choose(texts);
    }

    /// <summary>The choice for a pull that creates commits. It reads only what is in the repository before the fetch.</summary>
    /// <param name="source">The remote and the branch, or null for the upstream of the current branch.</param>
    public async Task<string[]> ForPullAsync(
        string repoPath,
        bool rebase,
        bool log,
        (string Remote, string Branch)? source,
        CancellationToken cancellationToken)
    {
        var encoding = await ReadCommitEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (encoding is null || !await ExistsAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var current = await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var remote = source?.Remote ?? await ReadConfigAsync(repoPath, $"branch.{current}.remote", cancellationToken).ConfigureAwait(false);
        var branch = source?.Branch ?? await ReadConfigAsync(repoPath, $"branch.{current}.merge", cancellationToken).ConfigureAwait(false);
        if (remote is null || branch is null)
        {
            return [];
        }

        var upstream = source is null ? "@{upstream}" : remote == "." ? $"refs/heads/{branch}" : $"refs/remotes/{remote}/{branch}";
        var hasUpstream = await ExistsAsync(repoPath, upstream, cancellationToken).ConfigureAwait(false);
        if (rebase)
        {
            return hasUpstream ? await ForRebaseAsync(repoPath, upstream, cancellationToken).ConfigureAwait(false) : [];
        }

        var url = await ReadAsync(repoPath, ["remote", "get-url", "--", remote], cancellationToken).ConfigureAwait(false);
        List<CommitText> names = [Name(branch), Name(current), Name(url.StandardOutput)];
        if (!names.Exists(name => name.Harmed))
        {
            return [];
        }

        if (!log && await ReadLogLimitAsync(repoPath, current, cancellationToken).ConfigureAwait(false) == 0)
        {
            return AsUtf8;
        }

        // The incoming subjects are unknown here. Without local commits the pull is most likely a fast-forward.
        return hasUpstream && (await ListAsync(repoPath, [$"{upstream}..HEAD"], cancellationToken).ConfigureAwait(false)).Count == 0
            ? []
            : throw new InvalidOperationException(CommitMessageRules.NameNeedsUtf8(encoding));
    }

    /// <summary>
    /// The choice for a merge commit, "--continue" or "--skip". It reads the message that git prepared,
    /// the stopped commit and the commits that the operation still has to write.
    /// </summary>
    public async Task<string[]> ForContinueAsync(string repoPath, bool skip, CancellationToken cancellationToken)
    {
        var encoding = await ReadCommitEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (encoding is null)
        {
            return [];
        }

        var gitDir = (await ReadAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();
        // The apply backend is not checked, so it runs as configured.
        if (Directory.Exists(Path.Combine(gitDir, "rebase-apply")))
        {
            return [];
        }

        var check = new CommitEncodingCheck(encoding);
        var texts = new List<CommitText>();
        foreach (var commit in await ReadObjectsAsync(repoPath, await ReadTodoAsync(gitDir, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false))
        {
            texts.Add(check.Converted(commit.Text(), commit.Encoding, commit.Name));
        }

        var rebaseDir = Path.Combine(gitDir, "rebase-merge");
        var stopped = ReadStoppedName(gitDir);
        if (!skip)
        {
            await AddPreparedAsync(repoPath, gitDir, stopped, texts, cancellationToken).ConfigureAwait(false);
        }

        // A rebase keeps the author of the stopped commit in a file. A cherry-pick reads it from the commit.
        var authorScript = Path.Combine(rebaseDir, "author-script");
        if (File.Exists(authorScript))
        {
            var bytes = await File.ReadAllBytesAsync(authorScript, cancellationToken).ConfigureAwait(false);
            var end = bytes.AsSpan().IndexOf((byte)'\n');
            var name = bytes.AsMemory(0, end < 0 ? bytes.Length : end);
            // "rebase --continue" reads this file as UTF-8 in every setting and damages other bytes.
            if (!skip && !Utf8.IsValid(name.Span) && await HasStagedChangesAsync(repoPath, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException(CommitMessageRules.AuthorNotUtf8(stopped));
            }

            texts.Add(CommitEncodingCheck.AsIs(name.Span, stopped));
        }

        List<string> others = [];
        if (File.Exists(Path.Combine(gitDir, "CHERRY_PICK_HEAD")) && !Directory.Exists(rebaseDir))
        {
            others.Add("CHERRY_PICK_HEAD");
        }

        foreach (var commit in await ReadObjectsAsync(repoPath, others, cancellationToken).ConfigureAwait(false))
        {
            texts.Add(check.Converted(commit.Author(), commit.Encoding, commit.Name));
        }

        // A fixup and an edit amend HEAD, so git writes HEAD again.
        if (File.Exists(Path.Combine(rebaseDir, "amend")) || File.Exists(Path.Combine(rebaseDir, "current-fixups")))
        {
            foreach (var commit in await ReadObjectsAsync(repoPath, ["HEAD"], cancellationToken).ConfigureAwait(false))
            {
                texts.Add(check.Converted(commit.Text(), commit.Encoding, commit.Name));
            }
        }

        return Choose(texts);
    }

    /// <summary>
    /// True when "commit --cleanup=strip" gives the same message as "git merge --continue".
    /// </summary>
    public async Task<bool> StripMatchesGitAsync(string repoPath, CancellationToken cancellationToken) =>
        await ReadCommitEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false) is not null
        && await ReadConfigAsync(repoPath, "commit.cleanup", cancellationToken).ConfigureAwait(false) is null or "strip" or "default"
        && await ReadCommentStringAsync(repoPath, cancellationToken).ConfigureAwait(false) != "auto";

    private static CommitText Name(string name) => CommitEncodingCheck.AsIs(Encoding.UTF8.GetBytes(name.Trim()), "a name");

    private static string[] Choose(List<CommitText> texts)
    {
        if (!texts.Exists(text => text.Harmed))
        {
            return [];
        }

        var unsafeIndex = texts.FindIndex(text => !text.SafeAsUtf8);
        return unsafeIndex < 0
            ? AsUtf8
            : throw new InvalidOperationException(CommitMessageRules.NoSafeEncoding(texts[unsafeIndex].Name));
    }

    // git writes SQUASH_MSG in the log output encoding, but the commit gets the label of the commit encoding.
    private async Task<string[]> ForSquashAsync(
        string repoPath,
        string branch,
        string encoding,
        CommitEncodingCheck check,
        CancellationToken cancellationToken)
    {
        var texts = await ReadRangesAsync(repoPath, [[$"HEAD..{branch}"]], check, cancellationToken).ConfigureAwait(false);
        var choice = Choose(texts);
        var logEncoding = await ReadConfigAsync(repoPath, "i18n.logOutputEncoding", cancellationToken).ConfigureAwait(false);
        var isUtf8Log = logEncoding is null || RewrittenMessages.NormalizeEncoding(logEncoding) is null;
        if (logEncoding is null || (choice.Length == 0 ? isUtf8Log || check.IsOwnName(logEncoding) : isUtf8Log))
        {
            return choice;
        }

        return [.. choice, "-c", $"i18n.logOutputEncoding={(choice.Length == 0 ? encoding : "UTF-8")}"];
    }

    private async Task<List<CommitText>> ReadRangesAsync(
        string repoPath,
        IReadOnlyList<string[]> ranges,
        CommitEncodingCheck check,
        CancellationToken cancellationToken)
    {
        var commits = new List<string>();
        foreach (var range in ranges)
        {
            commits.AddRange(await ListAsync(repoPath, range, cancellationToken).ConfigureAwait(false));
        }

        var objects = await ReadObjectsAsync(repoPath, commits, cancellationToken).ConfigureAwait(false);
        return objects.ConvertAll(commit => check.Converted(commit.Text(), commit.Encoding, commit.Name));
    }

    private async Task<List<string>> ListAsync(string repoPath, string[] range, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", .. range, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    // The names go to stdin: a long todo list does not fit on a command line.
    private async Task<List<StoredCommit>> ReadObjectsAsync(string repoPath, List<string> names, CancellationToken cancellationToken)
    {
        var commits = new List<StoredCommit>();
        if (names.Count == 0)
        {
            return commits;
        }

        using var output = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["cat-file", "--batch"],
            output,
            new GitOptions { BackgroundRead = true, StandardInput = string.Join('\n', names) + "\n" },
            cancellationToken).ConfigureAwait(false);
        var bytes = output.ToArray();
        var position = 0;
        while (position < bytes.Length)
        {
            var end = Array.IndexOf(bytes, (byte)'\n', position);
            var fields = Encoding.ASCII.GetString(bytes, position, end - position).Split(' ');
            position = end + 1;
            if (fields.Length != 3)
            {
                throw new InvalidOperationException($"git cannot read {fields[0]}.");
            }

            var size = int.Parse(fields[2], CultureInfo.InvariantCulture);
            commits.Add(new StoredCommit(fields[0][..7], bytes.AsMemory(position, size)));
            position += size + 1;
        }

        return commits;
    }

    // Comment lines can name files in UTF-8 and git removes them.
    private async Task AddPreparedAsync(
        string repoPath,
        string gitDir,
        string stopped,
        List<CommitText> texts,
        CancellationToken cancellationToken)
    {
        var value = await ReadCommentStringAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var comment = Encoding.UTF8.GetBytes(value == "auto" ? "#" : value);
        string[] files = ["MERGE_MSG", "SQUASH_MSG", "rebase-merge/message", "rebase-merge/message-squash", "rebase-merge/message-fixup"];
        foreach (var file in files)
        {
            var path = Path.Combine(gitDir, file);
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            foreach (var range in bytes.AsSpan().Split((byte)'\n'))
            {
                var line = bytes.AsSpan(range);
                if (!line.StartsWith(comment))
                {
                    texts.Add(CommitEncodingCheck.AsIs(line, stopped));
                }
            }
        }
    }

    private static string ReadStoppedName(string gitDir)
    {
        foreach (var file in new[] { "CHERRY_PICK_HEAD", "REVERT_HEAD", "MERGE_HEAD", "REBASE_HEAD" })
        {
            var path = Path.Combine(gitDir, file);
            if (File.Exists(path) && File.ReadAllText(path) is { Length: >= 7 } sha)
            {
                return sha[..7];
            }
        }

        return "The prepared message";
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

    /// <returns>i18n.commitEncoding as written, or null when it is not set or is UTF-8.</returns>
    private async Task<string?> ReadCommitEncodingAsync(string repoPath, CancellationToken cancellationToken)
    {
        var value = await ReadConfigAsync(repoPath, "i18n.commitEncoding", cancellationToken).ConfigureAwait(false);
        return value is not null && RewrittenMessages.NormalizeEncoding(value) is not null ? value : null;
    }

    private async Task<string?> ReadConfigAsync(string repoPath, string key, CancellationToken cancellationToken)
    {
        var result = await ReadAsync(repoPath, ["config", "--get", key], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private async Task<string> ReadCurrentBranchAsync(string repoPath, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["symbolic-ref", "--short", "-q", "HEAD"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();

    /// <returns>How many subjects git adds to a merge message.</returns>
    private async Task<int> ReadLogLimitAsync(string repoPath, string current, CancellationToken cancellationToken)
    {
        var options = await ReadConfigAsync(repoPath, $"branch.{current}.mergeoptions", cancellationToken).ConfigureAwait(false);
        var value = options?.Split(' ').LastOrDefault(option => option is "--log" or "--no-log" || option.StartsWith("--log=", StringComparison.Ordinal))
            is { } option
                ? option == "--no-log" ? "false" : option.Length > 6 ? option[6..] : "true"
                : await ReadConfigAsync(repoPath, "merge.log", cancellationToken).ConfigureAwait(false)
                    ?? await ReadConfigAsync(repoPath, "merge.summary", cancellationToken).ConfigureAwait(false);
        if (value?.ToLowerInvariant() is null or "false" or "no" or "off")
        {
            return 0;
        }

        return int.TryParse(value, out var count) ? count : DefaultLogLimit;
    }

    private async Task<bool> HasStagedChangesAsync(string repoPath, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["diff", "--cached", "--quiet"], cancellationToken).ConfigureAwait(false)).ExitCode == 1;

    private async Task<bool> UsesApplyBackendAsync(string repoPath, CancellationToken cancellationToken) =>
        await ReadConfigAsync(repoPath, "rebase.backend", cancellationToken).ConfigureAwait(false) == "apply";

    private async Task<bool> ExistsAsync(string repoPath, string revision, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["rev-parse", "--verify", "-q", revision], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    private async Task<bool> IsAncestorAsync(string repoPath, string ancestor, string commit, CancellationToken cancellationToken) =>
        (await ReadAsync(repoPath, ["merge-base", "--is-ancestor", ancestor, commit], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    private async Task<string> ReadCommentStringAsync(string repoPath, CancellationToken cancellationToken)
    {
        // The last of the two keys wins in git.
        var result = await ReadAsync(repoPath, ["config", "--get-regexp", "^core\\.comment(char|string)$"], cancellationToken).ConfigureAwait(false);
        var last = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.TrimEnd('\r');
        var value = last?[(last.IndexOf(' ') + 1)..];
        return value is null or "" ? "#" : value;
    }

    private Task<GitResult> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
}
