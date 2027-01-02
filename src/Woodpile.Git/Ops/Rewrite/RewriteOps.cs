using System.Globalization;
using System.Text;
using System.Text.Json;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Ops;

public sealed class RewriteOps
{
    public const string BackupPrefix = "refs/woodpile/backup/";

    private const string BackupMessagePrefix = "woodpile backup of refs/heads/";
    private const string BranchBackupMessagePrefix = "woodpile backup of deleted refs/heads/";
    private const string StashBackupMessagePrefix = "woodpile backup of dropped stash: ";
    private const string DiscardBackupMessagePrefix = "woodpile backup of discarded edits on ";
    private const string DetachedBranch = "detached";

    // Sub-folders, so that 0.1.x lists these backups but never resets a branch to them.
    private const string BranchBackupFolder = "branch/";
    private const string StashBackupFolder = "stash/";
    private const string DiscardBackupFolder = "discard/";

    private readonly GitRunner _runner;

    internal readonly record struct BackupEntry(string Path, string Mode, string Sha);

    public RewriteOps(GitRunner runner)
    {
        _runner = runner;
    }

    // Test seam (InternalsVisibleTo): another process creates the ref after its name is chosen.
    internal Action<string>? BeforeCreateRefBackupForTests { get; set; }

    // Test seam (InternalsVisibleTo): another process creates a file just before the final reset check.
    internal Action? BeforeResetForTests { get; set; }

    // Test seam (InternalsVisibleTo): a discard backup fails before any git command runs.
    internal Action? BeforeCreateDiscardBackupForTests { get; set; }

    // Test seam (InternalsVisibleTo): runs before a restored file's Unix mode changes.
    internal Action<string>? BeforeRestoreUnixModeSetForTests { get; set; }

    // Test seam (InternalsVisibleTo): replaces reading an existing file's Unix mode during a restore.
    internal Func<string, UnixFileMode>? ReadRestoreUnixModeForTests { get; set; }

    // Test seam (InternalsVisibleTo): runs before the reflog label of one listed backup is read.
    internal Func<CancellationToken, Task>? BeforeReadListedLabelForTests { get; set; }

    public static string FormatEditorCommand(string executablePath, string mode)
    {
        var normalized = executablePath.Replace('\\', '/');
        return $"\"{normalized}\" {mode}";
    }

    public static string SerializePlan(RewritePlan plan) =>
        JsonSerializer.Serialize(plan, RewritePlanJsonContext.Default.RewritePlan);

    public static RewritePlan? DeserializePlan(string json) =>
        JsonSerializer.Deserialize(json, RewritePlanJsonContext.Default.RewritePlan);

    public static bool ApplySequencePlan(string todoPath, RewritePlan plan)
    {
        if (string.IsNullOrWhiteSpace(todoPath) || !File.Exists(todoPath))
        {
            return false;
        }

        if (RewriteActionText.ToGitWord(plan.Action) is not { } action)
        {
            return false;
        }

        var text = File.ReadAllText(todoPath);
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var leading = line.Length - line.TrimStart().Length;
            var trimmed = line[leading..];
            var verbLength = trimmed.StartsWith("pick ", StringComparison.Ordinal) ? "pick ".Length
                : trimmed.StartsWith("p ", StringComparison.Ordinal) ? "p ".Length
                : 0;
            if (verbLength == 0)
            {
                continue;
            }

            var rest = trimmed[verbLength..].TrimStart();
            var separator = rest.IndexOfAny([' ', '\t', '\r']);
            var shortSha = separator >= 0 ? rest[..separator] : rest.TrimEnd('\r');
            if (shortSha.Length < 4 || !plan.Sha.StartsWith(shortSha, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var lineEnding = line.EndsWith('\r') ? "\r" : string.Empty;
            var remainder = separator >= 0 ? rest[separator..].TrimEnd('\r') : string.Empty;
            lines[i] = $"{line[..leading]}{action} {shortSha}{remainder}{lineEnding}";
            File.WriteAllText(todoPath, string.Join('\n', lines), TextEncodings.Utf8NoBom);
            return true;
        }

        return false;
    }

    public static void CopyMessageFile(string targetPath, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(sourcePath))
        {
            throw new ArgumentException("Message paths are required.");
        }

        var content = File.ReadAllText(sourcePath);
        File.WriteAllText(targetPath, content, TextEncodings.Utf8NoBom);
    }

    public async Task<RewriteOperationResult> RewordAsync(
        string repoPath,
        string sha,
        string newMessage,
        string executablePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(newMessage))
        {
            throw new ArgumentException("Commit message is required.", nameof(newMessage));
        }

        var check = await ReadRewordCheckAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        if (check.BlockedReason(newMessage) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        return await ExecuteRebaseAsync(
            repoPath,
            sha,
            RewriteAction.Reword,
            newMessage,
            executablePath,
            onOutput,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<RewordCheck> ReadRewordCheckAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        var message = await new StoredMessageReader(_runner).ReadAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        var rewritten = await ReadRewrittenMessagesAsync(repoPath, sha, RewriteAction.Reword, cancellationToken).ConfigureAwait(false);
        // Git labels the new message with i18n.commitEncoding, unless the rebase runs as UTF-8.
        // It cannot run as UTF-8 when it must keep the bytes of another message.
        var nonAsciiReason = rewritten is { OwnEncoding: not null, LegacyCommit: { } legacy }
            ? CommitMessageRules.AsciiOnly(legacy)
            : null;
        return new RewordCheck(message, rewritten.BlockedReason, nonAsciiReason);
    }

    public async Task<RewriteOperationResult> FixupAsync(
        string repoPath,
        string sha,
        string executablePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteRebaseAsync(
            repoPath,
            sha,
            RewriteAction.Fixup,
            await ReadCommitMessageAsync(repoPath, sha, cancellationToken).ConfigureAwait(false),
            executablePath,
            onOutput,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<RewriteOperationResult> DropAsync(
        string repoPath,
        string sha,
        string executablePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteRebaseAsync(
            repoPath,
            sha,
            RewriteAction.Drop,
            await ReadCommitMessageAsync(repoPath, sha, cancellationToken).ConfigureAwait(false),
            executablePath,
            onOutput,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<RewriteOperationResult> ExecuteRebaseAsync(
        string repoPath,
        string sha,
        RewriteAction action,
        string editorMessage,
        string executablePath,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        // The user can push in another program while a dialog is open.
        var eligibility = await CheckEligibilityAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        if (!eligibility.CanRewrite)
        {
            throw new InvalidOperationException(eligibility.Reason);
        }

        if (action == RewriteAction.Fixup && eligibility.IsRoot)
        {
            throw new InvalidOperationException("Cannot fixup the first commit of the repository.");
        }

        var rewritten = await ReadRewrittenMessagesAsync(repoPath, sha, action, cancellationToken).ConfigureAwait(false);
        if (rewritten.BlockedReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        var stored = await new StoredMessageReader(_runner).ReadAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        var backup = await CreateBackupAsync(repoPath, null, cancellationToken).ConfigureAwait(false);
        var keepBackup = false;
        var rebaseStarted = false;
        try
        {
            var headSha = await ReadHeadShaAsync(repoPath, cancellationToken).ConfigureAwait(false);
            if (action == RewriteAction.Reword && string.Equals(headSha, sha, StringComparison.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var unchanged = CommitMessageRules.IsUnchanged(stored, editorMessage);
                var reuse = stored.IsDamaged && unchanged;
                await _runner.RunAsync(
                    repoPath,
                    reuse
                        ? ["commit", "--amend", "--only", "--no-edit", "--cleanup=verbatim"]
                        : ["-c", "i18n.commitEncoding=UTF-8", "commit", "--amend", "--only", "-F", "-", .. unchanged ? new[] { "--cleanup=verbatim" } : []],
                    new GitOptions { StandardInput = reuse ? null : unchanged ? stored.Text + "\n" : editorMessage },
                    cancellationToken: CancellationToken.None,
                    onOutput: onOutput).ConfigureAwait(false);
                keepBackup = true;
                return new RewriteOperationResult(backup, await ReadHeadShaAsync(repoPath, CancellationToken.None).ConfigureAwait(false), false);
            }

            var isRoot = await IsRootCommitAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
            await new OverwriteCheck(_runner).ForHistoryEditAsync(repoPath, sha, isRoot, cancellationToken).ConfigureAwait(false);
            await new StashLossCheck(_runner).ForStashAsync(repoPath, includeUntracked: false, autostash: true, cancellationToken).ConfigureAwait(false);
            var messageFile = Path.Combine(Path.GetTempPath(), $"woodpile-rebase-msg-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(messageFile, editorMessage, TextEncodings.Utf8NoBom, cancellationToken).ConfigureAwait(false);
            try
            {
                var environment = new Dictionary<string, string>
                {
                    ["GIT_SEQUENCE_EDITOR"] = FormatEditorCommand(executablePath, "--seq-edit"),
                    ["GIT_EDITOR"] = FormatEditorCommand(executablePath, "--msg-edit"),
                    ["WOODPILE_REBASE_PLAN"] = SerializePlan(new RewritePlan(sha, action)),
                    ["WOODPILE_REBASE_MSG_FILE"] = messageFile,
                };
                var arguments = new List<string>
                {
                    "-c",
                    "commit.cleanup=whitespace",
                    "-c",
                    "rebase.abbreviateCommands=false",
                    "rebase",
                    "-i",
                    "--rebase-merges",
                    "--autostash",
                };
                if (isRoot)
                {
                    arguments.Add("--root");
                }
                else
                {
                    arguments.Add($"{sha}^");
                }

                if (action == RewriteAction.Reword && rewritten is { OwnEncoding: not null, LegacyCommit: null })
                {
                    arguments.InsertRange(0, ["-c", "i18n.commitEncoding=UTF-8"]);
                }

                cancellationToken.ThrowIfCancellationRequested();
                rebaseStarted = true;
                var result = await _runner.RunAsync(
                    repoPath,
                    arguments,
                    new GitOptions { ThrowOnError = false, AdditionalEnvironment = environment },
                    cancellationToken: CancellationToken.None,
                    onOutput: onOutput).ConfigureAwait(false);
                if (result.ExitCode != 0)
                {
                    var state = await new Parsing.StatusParser(_runner).ReadStateAsync(repoPath, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                    if (result.ExitCode == 1 && state == RepoState.Rebasing)
                    {
                        keepBackup = true;
                        return new RewriteOperationResult(
                            backup,
                            await ReadHeadShaAsync(repoPath, CancellationToken.None).ConfigureAwait(false),
                            true);
                    }

                    throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
                }

                keepBackup = true;
                return new RewriteOperationResult(
                    backup,
                    await ReadHeadShaAsync(repoPath, CancellationToken.None).ConfigureAwait(false),
                    false)
                {
                    AutostashConflictMessage = ReadAutostashConflictMessage(result),
                };
            }
            finally
            {
                try
                {
                    File.Delete(messageFile);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch when (!keepBackup && !rebaseStarted)
        {
            await DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Why a history edit of <paramref name="sha"/> would damage another commit message, or null.
    /// </summary>
    /// <param name="action">The history edit action.</param>
    public async Task<string?> ReadHistoryEditBlockAsync(
        string repoPath,
        string sha,
        RewriteAction action,
        CancellationToken cancellationToken = default) =>
        (await ReadRewrittenMessagesAsync(repoPath, sha, action, cancellationToken).ConfigureAwait(false)).BlockedReason;

    private async Task<RewrittenMessages> ReadRewrittenMessagesAsync(
        string repoPath,
        string sha,
        RewriteAction action,
        CancellationToken cancellationToken)
    {
        // Only descendants are written again. A merged side branch from before the commit stays.
        var ranges = new List<string[]> { new[] { "--ancestry-path", $"{sha}..HEAD" } };
        // A fixup writes the parent again, with the parent's message.
        if (action == RewriteAction.Fixup)
        {
            bool parentPublished;
            try
            {
                parentPublished = await new PublishedCheck(_runner)
                    .IsPublishedAsync(repoPath, $"{sha}^", cancellationToken).ConfigureAwait(false);
            }
            catch (GitException)
            {
                return new RewrittenMessages("Cannot check if the previous commit is already published.", null, null);
            }

            if (parentPublished)
            {
                return new RewrittenMessages("The previous commit is already pushed to a remote. Fixup is unavailable.", null, null);
            }

            ranges.Add(["-1", $"{sha}^"]);
        }

        using var log = new MemoryStream();
        foreach (var range in ranges)
        {
            await _runner.RunToStreamAsync(
                repoPath,
                ["log", "--no-show-signature", "--encoding=UTF-8", RewrittenMessages.LogFormat, .. range],
                log,
                new GitOptions { BackgroundRead = true },
                cancellationToken).ConfigureAwait(false);
        }

        var ownEncoding = await new StoredMessageReader(_runner).ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return RewrittenMessages.Read(log.ToArray(), ownEncoding);
    }

    internal static string? ReadAutostashConflictMessage(GitResult result)
    {
        // Git exits 0 in this case, so the warning in stderr is the only signal.
        return result.StandardError.Contains("resulted in conflicts", StringComparison.Ordinal)
            ? result.StandardError.Trim()
            : null;
    }

    private async Task<string> ReadHeadShaAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "HEAD"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    private async Task<bool> IsRootCommitAsync(string repoPath, string sha, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--parents", "-n", "1", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var line = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        return !string.IsNullOrEmpty(line) && line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1;
    }

    private async Task<string> ReadCommitMessageAsync(string repoPath, string sha, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%B", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.TrimEnd('\r', '\n') + "\n";
    }

    public async Task<RewriteBackup> CreateBackupAsync(
        string repoPath,
        string? branchName = null,
        CancellationToken cancellationToken = default)
    {
        var headSha = (await _runner.RunAsync(
            repoPath,
            ["rev-parse", "HEAD"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        var branch = string.IsNullOrWhiteSpace(branchName)
            ? await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false)
            : branchName;

        return await CreateRefBackupAsync(repoPath, BackupKind.Head, headSha, branch, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <param name="label">The branch name, or the stash message for <see cref="BackupKind.Stash"/>.</param>
    public async Task<RewriteBackup> CreateRefBackupAsync(
        string repoPath,
        BackupKind kind,
        string sha,
        string label,
        CancellationToken cancellationToken = default)
    {
        if (kind == BackupKind.Discard)
        {
            throw new ArgumentException("Discarded edits backups are created from working files.", nameof(kind));
        }

        var subjectResult = await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-1", "--format=%s", sha],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var subject = subjectResult.StandardOutput.Trim();

        var now = DateTimeOffset.Now;
        var timestamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        // A Branch ref keeps the full name, because the reflog expires and a restore must not lose a "/".
        // So its collision number goes after the time stamp, not after the name.
        string RefName(string number) => kind switch
        {
            BackupKind.Branch => $"{BackupPrefix}{BranchBackupFolder}{timestamp}{(number.Length > 0 ? "." : "")}{number}-{label}",
            BackupKind.Stash => $"{BackupPrefix}{StashBackupFolder}{timestamp}{(number.Length > 0 ? "-" : "")}{number}",
            _ => $"{BackupPrefix}{timestamp}-{SanitizeBranch(label)}{(number.Length > 0 ? "-" : "")}{number}",
        };
        const string noOldValue = "0000000000000000000000000000000000000000";
        var refName = RefName(string.Empty);
        var suffix = 2;
        while (true)
        {
            if (await RefExistsAsync(repoPath, refName, cancellationToken).ConfigureAwait(false))
            {
                refName = RefName(suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
                continue;
            }

            if (BeforeCreateRefBackupForTests is { } beforeCreate)
            {
                beforeCreate(refName);
            }

            try
            {
                await _runner.RunAsync(
                    repoPath,
                    ["update-ref", "--create-reflog", "-m", $"{MessagePrefix(kind)}{label}", refName, sha, noOldValue],
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return new RewriteBackup(refName, sha, now, label, subject, kind);
            }
            catch (GitException)
            {
                if (!await RefExistsAsync(repoPath, refName, cancellationToken).ConfigureAwait(false))
                {
                    throw;
                }

                refName = RefName(suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
            }
        }
    }

    /// <summary>
    /// Saves the current working content of existing files of <paramref name="paths"/> in a hidden backup commit.
    /// Missing files, folders and submodules are skipped. Returns null when nothing was on disk.
    /// </summary>
    public async Task<RewriteBackup?> CreateDiscardBackupAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        string? branchName = null,
        CancellationToken cancellationToken = default)
    {
        var files = SelectExistingFiles(repoPath, paths);
        if (files.Count == 0)
        {
            return null;
        }

        BeforeCreateDiscardBackupForTests?.Invoke();
        var branch = string.IsNullOrWhiteSpace(branchName)
            ? await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false)
            : branchName;
        var now = DateTimeOffset.Now;
        var timestamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var count = files.Count == 1 ? "1 file" : $"{files.Count} files";
        var subject = $"{branch}: {count}, woodpile discard backup {timestamp}";
        var parent = await ReadHeadShaOrNullAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var sha = await WorktreeTreeWriter.WriteCommitAsync(_runner, repoPath, files, subject, parent, cancellationToken)
            .ConfigureAwait(false);

        string RefName(string number) =>
            $"{BackupPrefix}{DiscardBackupFolder}{timestamp}{(number.Length > 0 ? "-" : "")}{number}";
        const string noOldValue = "0000000000000000000000000000000000000000";
        var refName = RefName(string.Empty);
        var suffix = 2;
        while (true)
        {
            if (await RefExistsAsync(repoPath, refName, cancellationToken).ConfigureAwait(false))
            {
                refName = RefName(suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
                continue;
            }

            if (BeforeCreateRefBackupForTests is { } beforeCreate)
            {
                beforeCreate(refName);
            }

            try
            {
                await _runner.RunAsync(
                    repoPath,
                    ["update-ref", "--create-reflog", "-m", $"{MessagePrefix(BackupKind.Discard)}{branch}", refName, sha, noOldValue],
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return new RewriteBackup(refName, sha, now, branch, subject, BackupKind.Discard);
            }
            catch (GitException)
            {
                if (!await RefExistsAsync(repoPath, refName, cancellationToken).ConfigureAwait(false))
                {
                    throw;
                }

                refName = RefName(suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
            }
        }
    }

    private static List<string> SelectExistingFiles(string repoPath, IReadOnlyList<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path) || !seen.Add(path))
            {
                continue;
            }

            var full = Path.Combine(repoPath, path.Replace('/', Path.DirectorySeparatorChar));
            var isLink = IsLink(full);
            if (Directory.Exists(full) && !isLink)
            {
                continue;
            }

            if (Directory.Exists(full) || File.Exists(full) || isLink)
            {
                files.Add(path);
            }
        }

        return files;
    }

    private static bool IsLink(string full)
    {
        try
        {
            return new FileInfo(full).LinkTarget is not null || new DirectoryInfo(full).LinkTarget is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<string?> ReadHeadShaOrNullAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public async Task<RewriteBackup> ResetWithBackupAsync(
        string repoPath,
        string sha,
        ResetMode mode,
        CancellationToken cancellationToken = default)
    {
        var backup = await CreateBackupAsync(repoPath, null, cancellationToken).ConfigureAwait(false);
        await new MergeOps(_runner).ApplyResetAsync(repoPath, sha, mode, cancellationToken).ConfigureAwait(false);
        return backup;
    }

    // Each label is one git process.
    private const int MaxLabelReads = 8;

    public async Task<IReadOnlyList<RewriteBackup>> ListBackupsAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["for-each-ref", "--format=%(refname)%00%(objectname)%00%(subject)", BackupPrefix],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var entries = new List<(string RefName, string Sha, string Subject)>();
        foreach (var rawLine in result.StandardOutput.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split('\0');
            if (fields.Length < 3)
            {
                continue;
            }

            entries.Add((fields[0], fields[1], fields[2]));
        }

        var backups = new RewriteBackup[entries.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, entries.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxLabelReads, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var entry = entries[index];
                var kind = KindOf(entry.RefName);
                ParseBackupName(entry.RefName, DateTimeOffset.Now, out var createdAt, out var nameFromRef);
                if (BeforeReadListedLabelForTests is { } beforeRead)
                {
                    await beforeRead(token).ConfigureAwait(false);
                }

                var label = await ReadBackupLabelAsync(repoPath, entry.RefName, token).ConfigureAwait(false)
                    ?? (kind is BackupKind.Stash or BackupKind.Discard ? entry.Subject : nameFromRef);
                backups[index] = new RewriteBackup(entry.RefName, entry.Sha, createdAt, label, entry.Subject, kind);
            }).ConfigureAwait(false);

        return backups
            .OrderByDescending(backup => backup.CreatedAt)
            .ThenByDescending(backup => backup.RefName, StringComparer.Ordinal)
            .ToList();
    }

    public const string UnfinishedOperationMessage = "Finish or abort the current merge, rebase, cherry-pick or revert first.";

    public const string TooManyFilesMessage =
        "Too many files that are not in git to stash without your other changes. Turn on \"Stash local changes first\".";

    // "git stash push" passes the paths on to other git commands as arguments, and Windows limits their length.
    private const int MaxPathStashLength = 20_000;

    /// <summary>Why the branch cannot be reset to a backup now, or null.</summary>
    public async Task<string?> ReadRestoreBlockedReasonAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var parser = new StatusParser(_runner);
        var state = await parser.ReadStateAsync(repoPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        return state is RepoState.Rebasing or RepoState.ApplyingPatches or RepoState.Merging or RepoState.CherryPicking or RepoState.Reverting
            || await parser.HasPendingSequenceAsync(repoPath, cancellationToken).ConfigureAwait(false)
            ? UnfinishedOperationMessage
            : null;
    }

    /// <summary>What a restore of this history backup replaces, or why it cannot run now. Changes nothing.</summary>
    public async Task<RestoreScan> ScanRestoreAsync(
        string repoPath,
        string backupRef,
        bool stashLocalChanges,
        CancellationToken cancellationToken = default)
    {
        if (await ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            return RestoreScan.Refused(blocked);
        }

        if (await ReadSubmoduleInTheWayAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false) is { } submodule)
        {
            return RestoreScan.Refused(
                $"{submodule} is a submodule and the backup has a file there. Move the folder out of the repository, then try again.");
        }

        if (await new HiddenEditCheck(_runner).ReadResetRefusalAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } hidden)
        {
            return RestoreScan.Refused(hidden);
        }

        var scan = await ScanLostByResetAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        return !stashLocalChanges
            && scan.Files.Sum(path => path.Length + 22) > MaxPathStashLength
            && await HasLocalChangesAsync(repoPath, cancellationToken).ConfigureAwait(false)
            ? RestoreScan.Refused(TooManyFilesMessage)
            : scan;
    }

    /// <summary>The commits that a reset to this backup takes off the branch and that a remote already has.</summary>
    /// <returns>One "short-sha subject" line for each commit, the newest first.</returns>
    public async Task<IReadOnlyList<string>> ReadPublishedLossAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken = default)
    {
        var options = new GitOptions { BackgroundRead = true };
        var removed = (await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--format=%H %s", $"{backupRef}..HEAD", "--"],
            options,
            cancellationToken: cancellationToken).ConfigureAwait(false))
            .StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (removed.Length == 0)
        {
            return [];
        }

        var local = (await _runner.RunAsync(
            repoPath,
            ["rev-list", "HEAD", "--not", backupRef, "--remotes", "--"],
            options,
            cancellationToken: cancellationToken).ConfigureAwait(false))
            .StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        return removed
            .Select(line => line.Split(' ', 2))
            .Where(parts => !local.Contains(parts[0]))
            .Select(parts => $"{parts[0][..7]} {parts[1]}")
            .ToList();
    }

    // A stash cannot hold a submodule folder, so it cannot make room for the file of the backup.
    private async Task<string?> ReadSubmoduleInTheWayAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken)
    {
        const string submoduleMode = "160000";
        var changes = await new IgnoredCollisionReader(_runner)
            .ReadRawDiffAsync(
                repoPath,
                ["diff-index", "--cached", "--no-renames", "--ignore-submodules=none", "-z", backupRef, "--"],
                cancellationToken)
            .ConfigureAwait(false);
        var removed = changes
            .Where(entry => entry.Status == 'D' && entry.OldMode != submoduleMode)
            .Select(entry => entry.Path)
            .ToList();
        return changes
            .Where(entry => entry.NewMode == submoduleMode && entry.OldMode != submoduleMode)
            // Status "A" has no file of the backup at this path, but it can have one above it.
            .Where(entry => entry.Status != 'A'
                || removed.Any(file => entry.Path.StartsWith(file + "/", StringComparison.Ordinal)))
            .Select(entry => entry.Path)
            .FirstOrDefault(path =>
            {
                var folder = Path.Combine(repoPath, path);
                return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
            });
    }

    private async Task<RestoreScan> ScanLostByResetAsync(string repoPath, string backupRef, CancellationToken cancellationToken)
    {
        var ignored = await new IgnoredCollisionReader(_runner)
            .ReadAsync(repoPath, backupRef, cancellationToken)
            .ConfigureAwait(false);
        if (ignored.Refusal is not null)
        {
            return ignored;
        }

        var all = await new ResetCollisionReader(_runner)
            .ReadAsync(repoPath, backupRef, cancellationToken)
            .ConfigureAwait(false);
        if (all.Refusal is not null)
        {
            return RestoreScan.Refused(all.Refusal);
        }

        var untracked = all.Files.Except(ignored.Files, StringComparer.Ordinal).ToList();
        return new RestoreScan(ignored.Files.Concat(untracked).Order(StringComparer.Ordinal).ToList(), null)
        {
            Untracked = untracked,
        };
    }

    public async Task<string?> UndoBackupAsync(
        string repoPath,
        string backupRef,
        bool stashLocalChanges,
        Action<string>? onStashed = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        EnsureBackupRef(backupRef);
        if (KindOf(backupRef) != BackupKind.Head)
        {
            throw new InvalidOperationException("This backup is not a history backup. The branch cannot be reset to it.");
        }

        if (await ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        var currentBranch = await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var backupBranch = await ReadBackupLabelAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        if (backupBranch is null)
        {
            ParseBackupName(backupRef, DateTimeOffset.Now, out _, out var legacyBranch);
            if (!string.Equals(SanitizeBranch(currentBranch), legacyBranch, StringComparison.Ordinal))
            {
                throw BranchMismatch(legacyBranch);
            }
        }
        else if (!string.Equals(backupBranch, currentBranch, StringComparison.Ordinal))
        {
            throw BranchMismatch(backupBranch);
        }

        var shortSha = (await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--short=7", $"{backupRef}^{{commit}}"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();

        var scan = await ScanRestoreAsync(repoPath, backupRef, stashLocalChanges, cancellationToken).ConfigureAwait(false);
        if (scan.Refusal is not null)
        {
            throw new InvalidOperationException(scan.Refusal);
        }

        // A full stash takes the untracked files itself. Only the ignored files must go into the index first.
        var files = stashLocalChanges ? scan.Files.Except(scan.Untracked, StringComparer.Ordinal).ToList() : scan.Files;
        // "git stash" fails while the index has a "git add -N" entry, so these files must be added first.
        var intentToAdd = stashLocalChanges || files.Count > 0
            ? await ReadIntentToAddAsync(repoPath, cancellationToken).ConfigureAwait(false)
            : [];
        var dirty = files.Count > 0
            && await HasLocalChangesAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var staged = dirty && !stashLocalChanges
            && await HasStagedChangesAsync(repoPath, cancellationToken).ConfigureAwait(false);

        if (stashLocalChanges)
        {
            await new StashLossCheck(_runner).ForStashAsync(repoPath, includeUntracked: true, autostash: false, cancellationToken).ConfigureAwait(false);
        }

        await CreateBackupAsync(repoPath, null, cancellationToken).ConfigureAwait(false);

        // The first write is done, so a cancel must not stop between the stash and the reset.
        string? stashMessage = null;
        if (stashLocalChanges || files.Count > 0)
        {
            var kind = scan.Untracked.Count > 0 ? "untracked files " : "ignored files ";
            var content = stashLocalChanges ? string.Empty
                : staged ? $"{kind}and staged changes "
                : kind;
            var message = $"Woodpile: {content}before restoring {shortSha}";
            // "stash push --all" would take every ignored file. Added by name, these files go into the normal
            // stash. With other changes that must not be stashed, only a stash of the paths can do it.
            var addFirst = files.Count > 0 && (stashLocalChanges || !dirty);
            // git decides what there is to stash. Only a new refs/stash value proves that a stash was made.
            var before = await ReadStashShaAsync(repoPath).ConfigureAwait(false);
            IReadOnlyList<string> added = addFirst ? files.Union(intentToAdd, StringComparer.Ordinal).ToList() : intentToAdd;
            try
            {
                if (added.Count > 0)
                {
                    await RunOnPathsAsync(repoPath, ["add", "--force"], added, onOutput).ConfigureAwait(false);
                }

                if (stashLocalChanges || addFirst)
                {
                    await new StashOps(_runner)
                        .CreateAsync(repoPath, message, includeUntracked: true, onOutput, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                else
                {
                    await StashPathsAsync(repoPath, message, files, onOutput).ConfigureAwait(false);
                }
            }
            catch (GitException) when (added.Count > 0)
            {
                // The files were not in the index before. "reset" would also drop a staged removal of them.
                if (await ReadStashShaAsync(repoPath).ConfigureAwait(false) == before)
                {
                    await RunOnPathsAsync(repoPath, ["rm", "--cached", "--quiet", "--force", "--ignore-unmatch"], added, onOutput)
                        .ConfigureAwait(false);
                    if (intentToAdd.Count > 0)
                    {
                        await RunOnPathsAsync(repoPath, ["add", "--force", "--intent-to-add"], intentToAdd, onOutput)
                            .ConfigureAwait(false);
                    }
                }

                throw;
            }
            finally
            {
                // A failed stash command can leave an entry, and the user must hear about it.
                if (await ReadStashShaAsync(repoPath).ConfigureAwait(false) != before)
                {
                    stashMessage = message;
                    onStashed?.Invoke(message);
                }
            }
        }

        BeforeResetForTests?.Invoke();
        var left = await ScanLostByResetAsync(repoPath, backupRef, CancellationToken.None).ConfigureAwait(false);
        if (left.Refusal is not null || left.Files.Count > 0)
        {
            throw new InvalidOperationException("Not all files in the way went into the stash. The branch was not reset.");
        }

        await _runner.RunAsync(
            repoPath,
            ["reset", "--hard", backupRef],
            cancellationToken: CancellationToken.None,
            onOutput: onOutput).ConfigureAwait(false);
        return stashMessage;
    }

    private async Task<IReadOnlyList<string>> ReadIntentToAddAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["diff-files", "--no-renames", "--ignore-submodules=all", "--diff-filter=A", "--name-only", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private async Task<bool> HasStagedChangesAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["diff", "--cached", "--quiet", "--ignore-submodules=dirty"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode != 0;
    }

    private async Task RunOnPathsAsync(
        string repoPath,
        IReadOnlyList<string> command,
        IReadOnlyList<string> paths,
        Action<string>? onOutput)
    {
        await _runner.RunAsync(
            repoPath,
            [.. command, "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = string.Concat(paths.Select(path => path + "\0")) },
            cancellationToken: CancellationToken.None,
            onOutput: onOutput).ConfigureAwait(false);
    }

    private async Task StashPathsAsync(
        string repoPath,
        string message,
        IReadOnlyList<string> paths,
        Action<string>? onOutput)
    {
        await _runner.RunAsync(
            repoPath,
            ["stash", "push", "--all", "-m", message, "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions
            {
                StandardInput = string.Concat(paths.Select(path => $":(literal){path}\0")),
                // As in StashOps: literal pathspec mode breaks the pathspecs that git stash builds itself.
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: CancellationToken.None,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<bool> HasLocalChangesAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        // Untracked files are named here because status.showUntrackedFiles=no hides them.
        // A change inside a submodule is left out: neither stash nor reset touches it.
        var result = await _runner.RunAsync(
            repoPath,
            ["status", "--porcelain=v2", "-z", "--no-show-stash", "--untracked-files=normal", "--ignore-submodules=dirty"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Length > 0;
    }

    private async Task<string> ReadStashShaAsync(string repoPath)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "-q", "--verify", "refs/stash"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    private static InvalidOperationException BranchMismatch(string branch) =>
        new($"This backup belongs to branch {branch}. Checkout {branch} first.");

    private async Task<string> ReadCurrentBranchAsync(string repoPath, CancellationToken cancellationToken)
    {
        var symbolic = await _runner.RunAsync(
            repoPath,
            ["symbolic-ref", "--short", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (symbolic.ExitCode != 0)
        {
            return DetachedBranch;
        }

        var branch = symbolic.StandardOutput.Trim();
        return string.IsNullOrWhiteSpace(branch) ? DetachedBranch : branch;
    }

    private async Task<string?> ReadBackupLabelAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-g", "-1", "--format=%gs", backupRef],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return null;
        }

        var prefix = MessagePrefix(KindOf(backupRef));
        var message = result.StandardOutput.Trim();
        return message.StartsWith(prefix, StringComparison.Ordinal) && message.Length > prefix.Length
            ? message[prefix.Length..]
            : null;
    }

    private static BackupKind KindOf(string backupRef)
    {
        var name = backupRef.StartsWith(BackupPrefix, StringComparison.Ordinal)
            ? backupRef[BackupPrefix.Length..]
            : backupRef;
        return name.StartsWith(BranchBackupFolder, StringComparison.Ordinal) ? BackupKind.Branch
            : name.StartsWith(StashBackupFolder, StringComparison.Ordinal) ? BackupKind.Stash
            : name.StartsWith(DiscardBackupFolder, StringComparison.Ordinal) ? BackupKind.Discard
            : BackupKind.Head;
    }

    private static string MessagePrefix(BackupKind kind) => kind switch
    {
        BackupKind.Branch => BranchBackupMessagePrefix,
        BackupKind.Stash => StashBackupMessagePrefix,
        BackupKind.Discard => DiscardBackupMessagePrefix,
        _ => BackupMessagePrefix,
    };

    private static string SanitizeBranch(string branch) =>
        branch.Replace('/', '-').Replace('\\', '-');

    /// <summary>Creates the deleted branch or stash entry again. The backup stays.</summary>
    public async Task RestoreRefBackupAsync(
        string repoPath,
        string backupRef,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        EnsureBackupRef(backupRef);
        var kind = KindOf(backupRef);
        if (kind is BackupKind.Head or BackupKind.Discard)
        {
            throw new InvalidOperationException("This backup is not a deleted branch or a dropped stash.");
        }

        var label = await ReadBackupLabelAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        if (label is null)
        {
            var backups = await ListBackupsAsync(repoPath, cancellationToken).ConfigureAwait(false);
            label = backups.First(backup => backup.RefName == backupRef).Branch;
        }

        IReadOnlyList<string> arguments;
        if (kind == BackupKind.Branch)
        {
            arguments = ["branch", "--no-track", "--", label, backupRef];
        }
        else
        {
            var sha = (await _runner.RunAsync(
                repoPath,
                ["rev-parse", "--verify", $"{backupRef}^{{commit}}"],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
            arguments = ["stash", "store", "-m", label, sha];
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <summary>The paths in the tree of a discarded edits backup.</summary>
    public async Task<IReadOnlyList<string>> ReadDiscardBackupFilesAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken = default)
    {
        var entries = await ReadDiscardBackupEntriesAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        return entries.Select(entry => entry.Path).ToList();
    }

    /// <summary>
    /// Restores the files of a discarded edits backup into the working tree. It writes the raw blob bytes, without
    /// smudge filters or line ending conversion, and creates a safety backup of the current files first. It does not
    /// change the index, HEAD or other files, and leaves the backup ref in place.
    /// </summary>
    /// <returns>The number of restored files.</returns>
    public async Task<int> RestoreDiscardBackupAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken = default)
    {
        if (await ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        var entries = await ReadDiscardBackupEntriesAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        if (entries.Count == 0)
        {
            return 0;
        }

        var gitlinks = await ReadGitlinksAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (FindRestoreObstacle(repoPath, entries, gitlinks) is { } obstacle)
        {
            throw new InvalidOperationException(obstacle);
        }

        RewriteBackup? safetyBackup = null;
        try
        {
            safetyBackup = await CreateDiscardBackupAsync(
                repoPath,
                entries.Select(entry => entry.Path).ToList(),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Nothing was restored. The current files could not be backed up first.\n{ReasonOf(exception)}",
                exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            foreach (var entry in entries)
            {
                await WriteRestoreEntryAsync(repoPath, entry).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            var saved = safetyBackup is null
                ? "No current files were on disk, so no safety backup was made."
                : $"The content these files had before the restore is in backup {safetyBackup.RefName}.";
            throw new InvalidOperationException(
                $"The restore is not complete. Some files were not restored.\n{saved}",
                exception);
        }

        return entries.Count;
    }

    private async Task<IReadOnlyList<BackupEntry>> ReadDiscardBackupEntriesAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken)
    {
        await EnsureDiscardBackupExistsAsync(repoPath, backupRef, cancellationToken).ConfigureAwait(false);
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-tree", "-r", "-z", "--full-tree", backupRef],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var entries = new List<BackupEntry>();
        foreach (var token in result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = token.IndexOf('\t');
            var path = tab >= 0 ? token[(tab + 1)..] : string.Empty;
            var header = tab >= 0 ? token[..tab] : token;
            var fields = header.Split(' ');
            if (fields.Length < 3
                || fields[1] != "blob"
                || fields[0] is not ("100644" or "100755" or "120000")
                || fields[2].Length == 0
                || path.Length == 0
                || !IsSafePath(path))
            {
                throw new InvalidOperationException("This backup has an entry that cannot be restored.");
            }

            entries.Add(new BackupEntry(path, fields[0], fields[2]));
        }

        return entries;
    }

    private async Task EnsureDiscardBackupExistsAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken)
    {
        EnsureBackupRef(backupRef);
        if (KindOf(backupRef) != BackupKind.Discard)
        {
            throw new InvalidOperationException("This backup is not a backup of discarded edits.");
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", $"{backupRef}^{{commit}}"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("This backup was not found.");
        }
    }

    internal async Task<HashSet<string>> ReadGitlinksAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "--stage", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var gitlinks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = token.IndexOf('\t');
            if (tab > 0 && token.StartsWith("160000 ", StringComparison.Ordinal))
            {
                gitlinks.Add(token[(tab + 1)..]);
            }
        }

        return gitlinks;
    }

    internal static string? FindRestoreObstacle(
        string repoPath,
        IReadOnlyList<BackupEntry> entries,
        IReadOnlySet<string> gitlinks)
    {
        var comparison = IsCaseInsensitiveFileSystem(repoPath)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var entry in entries)
        {
            var path = entry.Path;
            var segments = path.Split('/');
            for (var length = 1; length <= segments.Length; length++)
            {
                var part = string.Join('/', segments.Take(length));
                if (gitlinks.FirstOrDefault(link => string.Equals(link, part, comparison)) is { } gitlink)
                {
                    return $"Nothing was restored. '{gitlink}' is a submodule in the way. Move it, then try again.";
                }
            }

            for (var length = 1; length <= segments.Length; length++)
            {
                var part = string.Join('/', segments.Take(length));
                var full = Path.Combine(repoPath, string.Join(Path.DirectorySeparatorChar, segments.Take(length)));
                var isLink = IsLink(full);
                var isFolder = Directory.Exists(full);
                var isFile = File.Exists(full);
                if (length < segments.Length)
                {
                    if (isFolder && !isLink)
                    {
                        if (File.Exists(Path.Combine(full, ".git")) || Directory.Exists(Path.Combine(full, ".git")))
                        {
                            return $"Nothing was restored. '{part}' is a submodule in the way. Move it, then try again.";
                        }

                        continue;
                    }

                    if (isFolder || isFile || isLink)
                    {
                        return $"Nothing was restored. '{part}' is a folder or another file in the way. Move it, then try again.";
                    }

                    break;
                }

                if (isFolder)
                {
                    return $"Nothing was restored. '{path}' is a folder or another file in the way. Move it, then try again.";
                }
            }
        }

        return null;
    }

    internal static bool IsCaseInsensitiveFileSystem(string repoPath, Func<string, bool?>? pathExists = null)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath));
        var original = Path.Combine(root, ".git");
        var alternate = Path.Combine(root, ".GIT");
        var hasOriginal = pathExists is null ? TryPathExists(original) : pathExists(original);
        var hasAlternate = pathExists is null ? TryPathExists(alternate) : pathExists(alternate);
        if (hasOriginal == true && hasAlternate is bool insensitive)
        {
            return insensitive;
        }

        // If the directory cannot be probed, assume the file system may ignore case so a gitlink
        // cannot be bypassed by a case variant.
        return true;
    }

    private static bool? TryPathExists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>True when the working copy already has the link of the entry. A junction counts as a link.</summary>
    internal async Task<bool> HasLinkAsync(string repoPath, BackupEntry entry) =>
        entry.Mode == "120000"
        && new DirectoryInfo(Path.Combine(repoPath, entry.Path.Replace('/', Path.DirectorySeparatorChar))).LinkTarget is { } target
        && target == Encoding.UTF8.GetString(await ReadBlobBytesAsync(repoPath, entry.Sha).ConfigureAwait(false));

    internal async Task WriteRestoreEntryAsync(string repoPath, BackupEntry entry)
    {
        var full = Path.Combine(repoPath, entry.Path.Replace('/', Path.DirectorySeparatorChar));
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (entry.Mode == "120000")
        {
            var target = Encoding.UTF8.GetString(await ReadBlobBytesAsync(repoPath, entry.Sha).ConfigureAwait(false));
            RemoveFileOrLink(full);
            if (TargetIsDirectory(parent, target))
            {
                Directory.CreateSymbolicLink(full, target);
            }
            else
            {
                File.CreateSymbolicLink(full, target);
            }

            return;
        }

        var existingMode = ReadExistingUnixMode(full);
        if (IsLink(full))
        {
            RemoveFileOrLink(full);
        }

        await WriteRegularFileAtomicallyAsync(repoPath, full, entry, existingMode).ConfigureAwait(false);
    }

    private async Task WriteRegularFileAtomicallyAsync(
        string repoPath,
        string full,
        BackupEntry entry,
        UnixFileMode? existingMode)
    {
        var parent = Path.GetDirectoryName(full) ?? repoPath;
        var temp = Path.Combine(parent, $".woodpile-restore-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            UnixFileMode? defaultNewMode = null;
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows() && existingMode is not null)
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temp, options))
            {
                created = true;
                if (!OperatingSystem.IsWindows())
                {
                    if (existingMode is null)
                    {
                        defaultNewMode = File.GetUnixFileMode(temp);
                        SetRestoreUnixMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                }

                await _runner.RunToStreamAsync(
                    repoPath,
                    ["cat-file", "blob", entry.Sha],
                    stream,
                    new GitOptions(),
                    CancellationToken.None).ConfigureAwait(false);
            }

            ApplyUnixMode(temp, entry.Mode, existingMode, defaultNewMode);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (created)
            {
                TryDeleteFile(temp);
            }
        }
    }

    private UnixFileMode? ReadExistingUnixMode(string full)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(full);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (attributes.HasFlag(FileAttributes.Directory) || IsLink(full))
        {
            return null;
        }

        return ReadRestoreUnixModeForTests is { } readMode
            ? readMode(full)
            : File.GetUnixFileMode(full);
    }

    private void ApplyUnixMode(string path, string mode, UnixFileMode? existingMode, UnixFileMode? defaultNewMode)
    {
        if (!OperatingSystem.IsWindows())
        {
            var current = File.GetUnixFileMode(path);
            var desired = existingMode ?? defaultNewMode ?? current;
            if (mode == "100755")
            {
                if (desired.HasFlag(UnixFileMode.UserRead))
                {
                    desired |= UnixFileMode.UserExecute;
                }

                if (desired.HasFlag(UnixFileMode.GroupRead))
                {
                    desired |= UnixFileMode.GroupExecute;
                }

                if (desired.HasFlag(UnixFileMode.OtherRead))
                {
                    desired |= UnixFileMode.OtherExecute;
                }
            }
            else
            {
                desired &= ~(UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }

            if (desired != current)
            {
                SetRestoreUnixMode(path, desired);
            }
        }
    }

    private void SetRestoreUnixMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            BeforeRestoreUnixModeSetForTests?.Invoke(path);
            File.SetUnixFileMode(path, mode);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<byte[]> ReadBlobBytesAsync(string repoPath, string sha)
    {
        using var memory = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["cat-file", "blob", sha],
            memory,
            new GitOptions(),
            CancellationToken.None).ConfigureAwait(false);
        return memory.ToArray();
    }

    private static void RemoveFileOrLink(string full)
    {
        if (Directory.Exists(full) && new DirectoryInfo(full).LinkTarget is not null)
        {
            Directory.Delete(full);
        }
        else if (File.Exists(full) || new FileInfo(full).LinkTarget is not null)
        {
            File.Delete(full);
        }
    }

    private static bool TargetIsDirectory(string? parent, string target)
    {
        try
        {
            var path = Path.IsPathRooted(target)
                ? target
                : Path.Combine(parent ?? string.Empty, target.Replace('/', Path.DirectorySeparatorChar));
            return Directory.Exists(path) || target.EndsWith('/') || target.EndsWith('\\');
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static bool IsSafePath(string path)
    {
        if (path.StartsWith('/') || path.Contains('\0') || Path.IsPathRooted(path)
            || (OperatingSystem.IsWindows() && (path.Contains('\\') || path.Contains(':'))))
        {
            return false;
        }

        return path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");
    }

    private static string ReasonOf(Exception exception) =>
        exception is GitException git && git.StandardError.Trim() is { Length: > 0 } error ? error : exception.Message;

    public async Task DeleteBackupAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken = default)
    {
        EnsureBackupRef(backupRef);
        await _runner.RunAsync(
            repoPath,
            ["update-ref", "-d", backupRef],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the backup only while it still points to <paramref name="expectedSha"/>.</summary>
    public async Task DeleteBackupAsync(
        string repoPath,
        string backupRef,
        string expectedSha,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(expectedSha))
        {
            throw new ArgumentException("The expected backup commit is required.", nameof(expectedSha));
        }

        EnsureBackupRef(backupRef);
        await _runner.RunAsync(
            repoPath,
            ["update-ref", "-d", backupRef, expectedSha],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public static readonly TimeSpan OldBackupAge = TimeSpan.FromDays(30);

    public static IReadOnlyList<RewriteBackup> SelectOldBackups(IEnumerable<RewriteBackup> backups, DateTimeOffset cutoff) =>
        backups.Where(backup => backup.CreatedAt < cutoff).ToList();

    private async Task<bool> RefExistsAsync(
        string repoPath,
        string refName,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show-ref", "--verify", "--quiet", refName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    private static void EnsureBackupRef(string backupRef)
    {
        if (!backupRef.StartsWith(BackupPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException("Backup reference must be under refs/woodpile/backup/.", nameof(backupRef));
        }
    }

    private static void ParseBackupName(
        string refName,
        DateTimeOffset fallback,
        out DateTimeOffset createdAt,
        out string branch)
    {
        var suffix = refName.StartsWith(BackupPrefix, StringComparison.Ordinal)
            ? refName[BackupPrefix.Length..]
            : refName;
        var kind = KindOf(refName);
        if (kind != BackupKind.Head)
        {
            suffix = suffix[(suffix.IndexOf('/') + 1)..];
        }

        // "<time>.<number>-<name>" is a second Branch backup of the same second.
        if (kind == BackupKind.Branch && suffix.Length > 15 && suffix[15] == '.')
        {
            suffix = suffix[..15] + suffix[suffix.IndexOf('-', 15)..];
        }

        if (suffix.Length >= 15
            && DateTime.TryParseExact(
                suffix[..15],
                "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out var local))
        {
            createdAt = new DateTimeOffset(local);
            branch = suffix.Length > 16 ? suffix[16..] : "detached";
            return;
        }

        createdAt = fallback;
        branch = suffix;
    }

    public async Task<RewriteEligibility> CheckEligibilityAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return new RewriteEligibility(false, "No commit selected.", false);
        }

        var ancestor = await _runner.RunAsync(
            repoPath,
            ["merge-base", "--is-ancestor", sha, "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (ancestor.ExitCode != 0)
        {
            return new RewriteEligibility(false, "Commit is not on the current branch.", false);
        }

        var parentCount = await ReadParentCountAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        var isRoot = parentCount == 0;
        if (parentCount > 1)
        {
            return new RewriteEligibility(false, "Merge commits cannot be rewritten.", isRoot);
        }

        bool published;
        try
        {
            published = await new PublishedCheck(_runner).IsPublishedAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return new RewriteEligibility(false, "Cannot check if the commit is already published.", isRoot);
        }

        if (published)
        {
            return new RewriteEligibility(false, "Already pushed to a remote. Reword, Fixup and Drop are unavailable.", isRoot);
        }

        var merges = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--merges", "--max-count=1", $"{sha}..HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (merges.ExitCode != 0)
        {
            return new RewriteEligibility(false, "Cannot inspect commits between this commit and HEAD.", isRoot);
        }

        if (merges.StandardOutput.Trim().Length > 0)
        {
            return new RewriteEligibility(false, "There are merge commits between this commit and HEAD.", isRoot);
        }

        return new RewriteEligibility(true, null, isRoot);
    }

    private async Task<int> ReadParentCountAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--parents", "-n", "1", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var line = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(line))
        {
            return 0;
        }

        return line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length - 1;
    }
}
