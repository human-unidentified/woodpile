using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Saves the unsaved work of a working copy in hidden commits. The real index, HEAD and the working copy never change.
/// </summary>
public sealed class SnapshotOps
{
    public const string SnapshotPrefix = "refs/woodpile/snapshots/";

    public const string LockedMessage =
        "No snapshot was saved. Another git process is running, or it left the file index.lock in the git folder.";

    private const string RefTimeFormat = "yyyyMMdd-HHmmss-fff";

    private static readonly int TimedNameLength = SnapshotPrefix.Length + RefTimeFormat.Length;

    private const string TempIndexPrefix = "woodpile-snapshot-";
    private const string DetachedName = "detached";
    private const string SymlinkMode = "120000";

    // An automatic snapshot must not fill the disk, for example with build output that .gitignore does not have.
    private const long MaxAutoBytes = 500L * 1024 * 1024;

    private static readonly TimeSpan StaleTempAge = TimeSpan.FromDays(1);

    private readonly GitRunner _runner;
    private readonly RewriteOps _files;

    public SnapshotOps(GitRunner runner)
    {
        _runner = runner;
        _files = new RewriteOps(runner);
    }

    internal Action? BeforeRestoreWriteForTests { get; set; }

    /// <param name="knownState">The state of an earlier result. An equal state saves nothing and reads no file.</param>
    public Task<SnapshotResult> CreateAsync(
        string repoPath,
        string gitDir,
        SnapshotKind kind,
        long maxFileBytes,
        string? knownState = null,
        CancellationToken cancellationToken = default) =>
        CreateAsync(repoPath, gitDir, kind, maxFileBytes, knownState, requiredFiles: [], cancellationToken);

    /// <param name="requiredFiles">Files that the snapshot must have, also when they are ignored, hidden from git or large.</param>
    private async Task<SnapshotResult> CreateAsync(
        string repoPath,
        string gitDir,
        SnapshotKind kind,
        long maxFileBytes,
        string? knownState,
        IReadOnlyList<string> requiredFiles,
        CancellationToken cancellationToken)
    {
        if (File.Exists(Path.Combine(gitDir, "index.lock")))
        {
            throw new InvalidOperationException(LockedMessage);
        }

        DeleteStaleTempFiles(gitDir, DateTime.UtcNow);
        var head = await ReadRevisionAsync(repoPath, "HEAD^{commit}", cancellationToken).ConfigureAwait(false);
        var statusText = (await _runner.RunAsync(
            repoPath,
            ["status", "--porcelain=v2", "-z", "--untracked-files=all", "--ignore-submodules=all", "--no-renames"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput;
        var status = SnapshotStatus.Parse(statusText);

        var required = new HashSet<string>(requiredFiles, StringComparer.Ordinal);
        var stored = new List<string>();
        var removed = new List<string>();
        var skipped = new List<string>();
        var fileCount = 0;
        var totalBytes = 0L;
        var root = Path.GetDirectoryName(ToFullPath(repoPath, "x"))!;
        var linkedFolders = new Dictionary<string, bool>(StringComparer.Ordinal) { [root] = false };
        var state = new StringBuilder().Append(head).Append('\0').Append(statusText);
        foreach (var path in status.Changed)
        {
            var full = ToFullPath(repoPath, path);
            // git on Windows lists the files behind a junction, but they are not files of this repository.
            var cannotRestore = SnapshotStatus.HasUnusableName(path) || IsInLinkedFolder(Path.GetDirectoryName(full)!);
            var stamp = cannotRestore ? null : ReadStamp(full);
            state.Append('\0').Append(stamp);
            if (stamp is null && !cannotRestore)
            {
                // A file that only the index has stays as it is in the index, for example outside a sparse checkout.
                if (status.DeletedInWorktree.Contains(path) || status.Unmerged.Contains(path))
                {
                    removed.Add(path);
                }

                fileCount++;
            }
            else if (stamp is null
                || (!required.Contains(path) && stamp.LinkTarget is null && (stamp.Length > maxFileBytes || !CanRead(full))))
            {
                skipped.Add(path);
                if (status.Unmerged.Contains(path))
                {
                    // git writes no tree with a conflict in it.
                    removed.Add(path);
                }
            }
            else
            {
                stored.Add(path);
                totalBytes += stamp.Length;
                fileCount++;
            }
        }

        // A required file can be equal to HEAD, so the message names it for a later restore.
        var extra = requiredFiles.Where(path => ReadStamp(ToFullPath(repoPath, path)) is not null).ToList();
        stored.AddRange(extra.Except(status.Changed, StringComparer.Ordinal));

        var stateHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state.ToString())));
        if (kind == SnapshotKind.Auto && stateHash == knownState)
        {
            return new SnapshotResult(null, skipped, stateHash);
        }

        if (kind == SnapshotKind.Auto && totalBytes > MaxAutoBytes)
        {
            throw new InvalidOperationException("The unsaved files are too large for an automatic snapshot.");
        }

        var index = Path.Combine(gitDir, "index");
        var tree = await WorktreeTreeWriter.WriteTreeAsync(
            _runner,
            repoPath,
            Path.Combine(gitDir, $"{TempIndexPrefix}{Guid.NewGuid():N}.index"),
            File.Exists(index) ? index : null,
            stored,
            removed,
            cancellationToken).ConfigureAwait(false);
        var branch = await ReadBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (kind != SnapshotKind.Safety && await IsSavedAsync(repoPath, head, tree, branch, status, cancellationToken).ConfigureAwait(false))
        {
            return new SnapshotResult(null, skipped, stateHash);
        }

        var message = new SnapshotMessage(branch, kind, fileCount, skipped, extra);
        var sha = await WorktreeTreeWriter.WriteCommitObjectAsync(_runner, repoPath, tree, message.Format(), head, cancellationToken)
            .ConfigureAwait(false);
        var now = DateTimeOffset.Now;
        var refName = await CreateRefAsync(repoPath, sha, now, cancellationToken).ConfigureAwait(false);
        var snapshot = new WorktreeSnapshot(refName, sha, tree, now, branch, kind, fileCount, skipped);
        return new SnapshotResult(snapshot, skipped, stateHash);

        bool IsInLinkedFolder(string folder)
        {
            if (!linkedFolders.TryGetValue(folder, out var isLinked))
            {
                isLinked = IsInLinkedFolder(Path.GetDirectoryName(folder)!) || new DirectoryInfo(folder).LinkTarget is not null;
                linkedFolders[folder] = isLinked;
            }

            return isLinked;
        }
    }

    /// <summary>The snapshots of all worktrees of the repository, newest first.</summary>
    public async Task<IReadOnlyList<WorktreeSnapshot>> ListAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["-c", "i18n.logOutputEncoding=UTF-8", "for-each-ref", "--format=%(refname)%00%(objectname)%00%(tree)%00%(committerdate:unix)%00%(contents)%00", SnapshotPrefix],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParseList(result.StandardOutput);
    }

    internal static IReadOnlyList<WorktreeSnapshot> ParseList(string output)
    {
        const int fieldCount = 5;
        var fields = output.Split('\0');
        var snapshots = new List<WorktreeSnapshot>();
        for (var i = 0; i + fieldCount < fields.Length; i += fieldCount)
        {
            if (!long.TryParse(fields[i + 3], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            {
                continue;
            }

            var message = SnapshotMessage.Parse(fields[i + 4].Replace("\r\n", "\n", StringComparison.Ordinal));
            snapshots.Add(new WorktreeSnapshot(
                fields[i].TrimStart('\r', '\n'),
                fields[i + 1],
                fields[i + 2],
                DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime(),
                message.Branch,
                message.Kind,
                message.FileCount,
                message.SkippedFiles));
        }

        // The commit date has only seconds. The ref name has milliseconds, and a number when that is not enough.
        return snapshots
            .OrderByDescending(snapshot => snapshot.CreatedAt.ToUnixTimeSeconds())
            .ThenByDescending(snapshot => snapshot.RefName[..Math.Min(snapshot.RefName.Length, TimedNameLength)], StringComparer.Ordinal)
            .ThenByDescending(snapshot => snapshot.RefName.Length)
            .ThenByDescending(snapshot => snapshot.RefName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The snapshots that the limits remove. The newest one always stays. The count is only for automatic snapshots
    /// of one branch, so they never push out a snapshot that the user or a restore made.
    /// </summary>
    public static IReadOnlyList<WorktreeSnapshot> SelectOld(
        IReadOnlyList<WorktreeSnapshot> snapshots,
        int keepDays,
        int keepCount,
        DateTimeOffset now)
    {
        var old = new List<WorktreeSnapshot>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < snapshots.Count; i++)
        {
            var snapshot = snapshots[i];
            var isOverCount = false;
            if (snapshot.Kind == SnapshotKind.Auto)
            {
                var count = counts.GetValueOrDefault(snapshot.Branch) + 1;
                counts[snapshot.Branch] = count;
                isOverCount = count > keepCount;
            }

            if (i > 0 && (isOverCount || snapshot.CreatedAt < now.AddDays(-keepDays)))
            {
                old.Add(snapshot);
            }
        }

        return old;
    }

    /// <summary>Deletes each snapshot only while its ref still points to the same commit.</summary>
    public async Task DeleteAsync(
        string repoPath,
        IReadOnlyList<WorktreeSnapshot> snapshots,
        CancellationToken cancellationToken = default)
    {
        if (snapshots.Count == 0)
        {
            return;
        }

        var input = new StringBuilder();
        foreach (var snapshot in snapshots)
        {
            EnsureSnapshotRef(snapshot.RefName);
            input.Append("delete ").Append(snapshot.RefName).Append(' ').Append(snapshot.Sha).Append('\n');
        }

        await _runner.RunAsync(
            repoPath,
            ["update-ref", "--stdin"],
            new GitOptions { StandardInput = input.ToString(), AdditionalEnvironment = NoQuestions },
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The files that a restore of this snapshot writes.</summary>
    public async Task<IReadOnlyList<string>> ReadFilesAsync(
        string repoPath,
        WorktreeSnapshot snapshot,
        CancellationToken cancellationToken = default) =>
        (await ReadEntriesAsync(repoPath, snapshot, cancellationToken).ConfigureAwait(false)).Select(entry => entry.Path).ToList();

    /// <summary>
    /// Writes the files of the snapshot that had unsaved work. It saves the current content of these files in a safety
    /// snapshot first. It deletes no file and does not change the index or HEAD.
    /// </summary>
    public async Task<SnapshotRestoreResult> RestoreAsync(
        string repoPath,
        string gitDir,
        WorktreeSnapshot snapshot,
        long maxFileBytes,
        CancellationToken cancellationToken = default)
    {
        if (await _files.ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        var entries = await ReadEntriesAsync(repoPath, snapshot, cancellationToken).ConfigureAwait(false);
        if (entries.Count == 0)
        {
            throw new InvalidOperationException("This snapshot has no files to restore.");
        }

        // A link to a folder would block the restore, and a new link can need more rights than the user has.
        var changed = new HashSet<RewriteOps.BackupEntry>();
        foreach (var entry in entries)
        {
            if (!await _files.HasLinkAsync(repoPath, entry).ConfigureAwait(false))
            {
                changed.Add(entry);
            }
        }

        var gitlinks = await _files.ReadGitlinksAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (RewriteOps.FindRestoreObstacle(repoPath, changed.ToList(), gitlinks) is { } obstacle)
        {
            throw new InvalidOperationException(obstacle);
        }

        var stamps = entries.Select(entry => ReadStamp(ToFullPath(repoPath, entry.Path))).ToList();
        WorktreeSnapshot safety;
        try
        {
            var result = await CreateAsync(
                repoPath,
                gitDir,
                SnapshotKind.Safety,
                maxFileBytes,
                knownState: null,
                entries.Select(entry => entry.Path).ToList(),
                cancellationToken).ConfigureAwait(false);
            safety = result.Snapshot!;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                "Nothing was restored. Woodpile could not save the current files in a snapshot first.",
                exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        BeforeRestoreWriteForTests?.Invoke();
        var written = 0;
        try
        {
            for (; written < entries.Count; written++)
            {
                var entry = entries[written];
                if (ReadStamp(ToFullPath(repoPath, entry.Path)) != stamps[written])
                {
                    throw new InvalidOperationException($"'{entry.Path}' changed during the restore.");
                }

                if (changed.Contains(entry))
                {
                    await _files.WriteRestoreEntryAsync(repoPath, entry).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            var reason = exception is InvalidOperationException ? $" {exception.Message}" : string.Empty;
            throw new InvalidOperationException(
                $"The restore is not complete. {written} of {entries.Count} files were restored.{reason}\n"
                + $"The content before the restore is in the snapshot of {safety.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss} ({safety.ShortSha}).",
                exception);
        }

        return new SnapshotRestoreResult(entries.Count, safety);
    }

    internal static void DeleteStaleTempFiles(string gitDir, DateTime nowUtc)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(gitDir, TempIndexPrefix + "*"))
            {
                var isOwn = path.EndsWith(".index", StringComparison.Ordinal) || path.EndsWith(".index.lock", StringComparison.Ordinal);
                if (isOwn && nowUtc - File.GetLastWriteTimeUtc(path) > StaleTempAge)
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next snapshot tries again.
        }
    }

    private static IReadOnlyDictionary<string, string> NoQuestions { get; } =
        new Dictionary<string, string> { [AskPass.ModeVariable] = AskPass.DenyMode };

    private async Task<bool> IsSavedAsync(
        string repoPath,
        string? head,
        string tree,
        string branch,
        SnapshotStatus status,
        CancellationToken cancellationToken)
    {
        var isClean = head is null
            ? status.Changed.Count == 0
            : await ReadRevisionAsync(repoPath, $"{head}^{{tree}}", cancellationToken).ConfigureAwait(false) == tree;
        if (isClean)
        {
            return true;
        }

        var snapshots = await ListAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return snapshots.FirstOrDefault(snapshot => snapshot.Branch == branch)?.TreeSha == tree;
    }

    private async Task<string> CreateRefAsync(
        string repoPath,
        string sha,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var name = SnapshotPrefix + now.ToString(RefTimeFormat, CultureInfo.InvariantCulture);
        var refName = name;
        for (var number = 2; ; number++)
        {
            if (await ReadRevisionAsync(repoPath, refName, cancellationToken).ConfigureAwait(false) is null)
            {
                try
                {
                    // The empty old value means that the ref must not exist.
                    await _runner.RunAsync(
                        repoPath,
                        ["update-ref", refName, sha, string.Empty],
                        new GitOptions { AdditionalEnvironment = NoQuestions },
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    return refName;
                }
                catch (GitException)
                {
                    if (await ReadRevisionAsync(repoPath, refName, cancellationToken).ConfigureAwait(false) is null)
                    {
                        throw;
                    }
                }
            }

            refName = $"{name}-{number.ToString(CultureInfo.InvariantCulture)}";
        }
    }

    private async Task<IReadOnlyList<RewriteOps.BackupEntry>> ReadEntriesAsync(
        string repoPath,
        WorktreeSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        EnsureSnapshotRef(snapshot.RefName);
        var messageText = (await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-1", "--format=%B", snapshot.Sha, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput;
        var message = SnapshotMessage.Parse(messageText.Replace("\r\n", "\n", StringComparison.Ordinal));
        var diff = (await _runner.RunAsync(
            repoPath,
            ["diff-tree", "-r", "-z", "--raw", "--no-renames", "--no-commit-id", "--no-abbrev", "--root", "--diff-filter=AMT", snapshot.Sha, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput;

        var skipped = new HashSet<string>(message.SkippedFiles, StringComparer.Ordinal);
        var entries = new List<RewriteOps.BackupEntry>();
        var added = new HashSet<string>(StringComparer.Ordinal);
        var tokens = diff.Split('\0');
        for (var i = 0; i + 1 < tokens.Length; i += 2)
        {
            // ":<old mode> <new mode> <old sha> <new sha> <letter>"
            var fields = tokens[i].Split(' ');
            if (fields[4] == "A")
            {
                added.Add(tokens[i + 1]);
            }

            AddEntry(fields[1], fields[3], tokens[i + 1]);
        }

        const int batch = 100;
        for (var start = 0; start < message.ExtraFiles.Count; start += batch)
        {
            var listing = (await _runner.RunAsync(
                repoPath,
                ["ls-tree", "-z", "--full-tree", snapshot.Sha, "--", .. message.ExtraFiles.Skip(start).Take(batch)],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput;
            foreach (var token in listing.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = token.IndexOf('\t');
                var fields = token[..tab].Split(' ');
                AddEntry(fields[0], fields[2], token[(tab + 1)..]);
            }
        }

        // After a rename that changes only the letter case, the old and the new name are one file on Windows.
        return entries
            .GroupBy(
                entry => entry.Path,
                RewriteOps.IsCaseInsensitiveFileSystem(repoPath) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(names => names.OrderByDescending(entry => added.Contains(entry.Path)).First())
            .ToList();

        void AddEntry(string mode, string sha, string path)
        {
            if (mode is not ("100644" or "100755" or SymlinkMode) || skipped.Contains(path))
            {
                return;
            }

            if (!RewriteOps.IsSafePath(path) || SnapshotStatus.HasUnusableName(path))
            {
                throw new InvalidOperationException("This snapshot has an entry that cannot be restored.");
            }

            entries.Add(new RewriteOps.BackupEntry(path, mode, sha));
        }
    }

    private async Task<string?> ReadRevisionAsync(string repoPath, string revision, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", revision],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private async Task<string> ReadBranchAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["symbolic-ref", "--short", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : DetachedName;
    }

    private static void EnsureSnapshotRef(string refName)
    {
        if (!refName.StartsWith(SnapshotPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A snapshot reference must be under {SnapshotPrefix}.", nameof(refName));
        }
    }

    private static string ToFullPath(string repoPath, string path) =>
        Path.Combine(repoPath, path.Replace('/', Path.DirectorySeparatorChar));

    private static bool CanRead(string full)
    {
        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record Stamp(long Length, DateTime WrittenUtc, string? LinkTarget);

    /// <returns>Null when the path has no file and no link.</returns>
    private static Stamp? ReadStamp(string full)
    {
        var file = new FileInfo(full);
        if (file.LinkTarget is { } target || (target = new DirectoryInfo(full).LinkTarget) is not null)
        {
            return new Stamp(0, file.LastWriteTimeUtc, target);
        }

        return file.Exists ? new Stamp(file.Length, file.LastWriteTimeUtc, null) : null;
    }
}
