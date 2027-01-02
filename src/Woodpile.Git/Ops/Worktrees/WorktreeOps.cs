using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Processes;
using Woodpile.Platform.Storage;
using Woodpile.Platform.Text;

namespace Woodpile.Git.Ops;

public sealed class WorktreeOps
{
    private const int DefaultMaxInitialActivityFiles = 2000;
    private static readonly TimeSpan MetadataLockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MetadataLockRetryDelay = TimeSpan.FromMilliseconds(10);

    private readonly GitRunner _runner;
    private readonly WorktreeParser _worktreeParser;
    private readonly StatusParser _statusParser;
    private readonly int _maxInitialActivityFiles;

    // Test seam (InternalsVisibleTo): another writer holds the labels lock.
    internal Action? MetadataLockBusy { get; set; }

    public WorktreeOps(GitRunner runner, int maxInitialActivityFiles = DefaultMaxInitialActivityFiles)
    {
        _runner = runner;
        _worktreeParser = new WorktreeParser(runner);
        _statusParser = new StatusParser(runner);
        _maxInitialActivityFiles = maxInitialActivityFiles;
    }

    public static string BuildWorktreePath(string mainPath, string branchName, string? template = null)
    {
        var folder = branchName.Trim().Replace('/', '-').Replace('\\', '-');
        var pattern = string.IsNullOrWhiteSpace(template) ? Settings.WorktreeSettings.DefaultPathTemplate : template.Trim();
        var relative = pattern
            .Replace("{repo}", Path.GetFileName(Path.TrimEndingDirectorySeparator(mainPath)))
            .Replace("{branch}", folder)
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        return Path.IsPathRooted(relative)
            ? Path.GetFullPath(relative)
            : Path.GetFullPath(Path.Combine(mainPath, relative));
    }

    public Task<IReadOnlyList<WorktreeInfo>> ListAsync(
        string repoPath,
        CancellationToken cancellationToken = default) =>
        _worktreeParser.ReadAsync(repoPath, cancellationToken);

    public Task<RepoStatus> ReadStatusAsync(
        string worktreePath,
        CancellationToken cancellationToken = default) =>
        _statusParser.ReadStatusAsync(worktreePath, cancellationToken: cancellationToken);

    public async Task<bool> EnsureExcludeAsync(
        string commonDir,
        CancellationToken cancellationToken = default)
    {
        var infoDirectory = Path.Combine(commonDir, "info");
        Directory.CreateDirectory(infoDirectory);
        var excludePath = Path.Combine(infoDirectory, "exclude");
        const string entry = "/.worktrees/";
        if (File.Exists(excludePath))
        {
            var existing = await File.ReadAllTextAsync(excludePath, cancellationToken).ConfigureAwait(false);
            if (existing
                .Split('\n')
                .Any(line => string.Equals(line.Trim(), entry, StringComparison.Ordinal)))
            {
                return false;
            }

            var separator = existing.Length > 0 && !existing.EndsWith('\n') ? Environment.NewLine : string.Empty;
            await File.AppendAllTextAsync(
                excludePath,
                separator + entry + Environment.NewLine,
                TextEncodings.Utf8NoBom,
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        await File.WriteAllTextAsync(excludePath, entry + Environment.NewLine, TextEncodings.Utf8NoBom, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task AddAsync(
        string repoPath,
        string branchName,
        string worktreePath,
        string? basePoint,
        bool existingBranch,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        if (string.IsNullOrWhiteSpace(worktreePath))
        {
            throw new ArgumentException("Worktree path is required.", nameof(worktreePath));
        }

        var arguments = new List<string> { "worktree", "add" };
        if (existingBranch)
        {
            arguments.Add(worktreePath);
            arguments.Add(branchName);
        }
        else
        {
            arguments.Add("-b");
            arguments.Add(branchName);
            arguments.Add(worktreePath);
            arguments.Add(string.IsNullOrWhiteSpace(basePoint) ? "HEAD" : basePoint);
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <returns>The backup of a detached HEAD that no ref contains, or null.</returns>
    public async Task<RewriteBackup?> RemoveAsync(
        string repoPath,
        string worktreePath,
        bool force,
        Action<string>? onOutput = null,
        Func<CancellationToken, Task>? beforeRemove = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "worktree", "remove" };
        if (force)
        {
            arguments.Add("--force");
        }

        arguments.Add(worktreePath);
        var folderExists = Directory.Exists(worktreePath);
        var initialHead = await ReadDetachedHeadAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false);
        var backup = initialHead is { } head && await IsOnNoRefAsync(repoPath, head, [], cancellationToken).ConfigureAwait(false)
            ? await new RewriteOps(_runner)
                .CreateRefBackupAsync(repoPath, BackupKind.Branch, head, DetachedBackupName(worktreePath), cancellationToken)
                .ConfigureAwait(false)
            : null;
        try
        {
            if (beforeRemove is not null)
            {
                await beforeRemove(cancellationToken).ConfigureAwait(false);
            }
            if (await ReadDetachedHeadAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false) != initialHead)
            {
                throw new InvalidOperationException("Nothing was deleted. The worktree's detached HEAD changed. Delete it again to check its commits.");
            }
            if (backup is null
                && initialHead is { } capturedHead
                && await IsOnNoRefAsync(repoPath, capturedHead, [], cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("Nothing was deleted. The worktree's detached HEAD is no longer kept by any ref. Delete it again to back it up.");
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            if (backup is not null
                && Directory.Exists(worktreePath) == folderExists
                && await TryReadDetachedHeadAsync(repoPath, worktreePath).ConfigureAwait(false) == backup.Sha)
            {
                await new RewriteOps(_runner)
                    .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            throw;
        }

        try
        {
            await _runner.RunAsync(
                repoPath,
                arguments,
                cancellationToken: backup is null ? cancellationToken : CancellationToken.None,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (GitException) when (backup is not null)
        {
            // git can fail halfway, with the HEAD of the worktree already gone. Then only the backup has the commits.
            if (Directory.Exists(worktreePath) == folderExists
                && await TryReadDetachedHeadAsync(repoPath, worktreePath).ConfigureAwait(false) == backup.Sha)
            {
                await new RewriteOps(_runner)
                    .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            throw;
        }

        return backup;
    }

    /// <summary>The branch name of the backup. A restore creates this branch.</summary>
    public static string DetachedBackupName(string worktreePath)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(worktreePath));
        // Only characters that git allows at every place of a branch name.
        return "detached-" + string.Concat(name.Select(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' ? letter : '-'));
    }

    /// <summary>The commit of a detached HEAD that no branch, tag or other ref contains, or null.</summary>
    public async Task<string?> ReadLostHeadAsync(
        string repoPath,
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        return await ReadDetachedHeadAsync(repoPath, worktreePath, cancellationToken).ConfigureAwait(false) is { } head
            && await IsOnNoRefAsync(repoPath, head, [], cancellationToken).ConfigureAwait(false)
            ? head
            : null;
    }

    /// <summary>The missing worktrees on a detached HEAD whose commit no branch, tag or other ref contains.</summary>
    public async Task<IReadOnlyList<WorktreeInfo>> ReadLostPruneHeadsAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var lost = new List<WorktreeInfo>();
        // The commit comes from the list. When only the ".git" file is gone, git in that folder reads another repository.
        foreach (var worktree in await ListAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            // git shows only zeros for a HEAD that it cannot read.
            if (worktree is { IsPrunable: true, Branch: null }
                && worktree.HeadSha.Any(digit => digit != '0')
                && await IsOnNoRefAsync(repoPath, worktree.HeadSha, [], cancellationToken).ConfigureAwait(false))
            {
                lost.Add(worktree);
            }
        }

        return lost;
    }

    /// <summary>True when the commit exists and no branch, tag or other ref contains it.</summary>
    /// <param name="gitOptions">Options of git itself, before the command.</param>
    internal async Task<bool> IsOnNoRefAsync(string repoPath, string sha, IReadOnlyList<string> gitOptions, CancellationToken cancellationToken)
    {
        // git gives this exit code when the commit does not exist. Then there is nothing to keep.
        const int noSuchCommit = 129;
        string[] arguments = [.. gitOptions, "for-each-ref", "--contains", sha, "--format=%(refname)"];
        var refs = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = noSuchCommit },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (refs.ExitCode == noSuchCommit)
        {
            return false;
        }

        if (refs.ExitCode != 0)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, refs.ExitCode, refs.StandardError);
        }

        // These refs belong to one worktree and go away with an operation in it.
        string[] temporary = ["refs/bisect/", "refs/rewritten/", "refs/worktree/"];
        return refs.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .All(name => temporary.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));
    }

    private async Task<string?> TryReadDetachedHeadAsync(string repoPath, string worktreePath)
    {
        try
        {
            return await ReadDetachedHeadAsync(repoPath, worktreePath, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private async Task<string?> ReadDetachedHeadAsync(string repoPath, string worktreePath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(worktreePath))
        {
            // git still knows the HEAD of a worktree whose folder is gone.
            return (await ListAsync(repoPath, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(worktree => PathText.Same(worktree.Path, worktreePath)) is { Branch: null, HeadSha.Length: > 0 } gone
                ? gone.HeadSha
                : null;
        }

        string[] arguments = ["symbolic-ref", "--quiet", "HEAD"];
        var branch = await _runner.RunAsync(
            worktreePath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (branch.ExitCode == 0)
        {
            return null;
        }

        // Exit code 1 means a detached HEAD.
        if (branch.ExitCode != 1)
        {
            throw new GitException(_runner.ExecutablePath, arguments, worktreePath, branch.ExitCode, branch.StandardError);
        }

        var head = await _runner.RunAsync(
            worktreePath,
            ["rev-parse", "--verify", "HEAD^{commit}"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return head.StandardOutput.Trim();
    }

    public async Task LockAsync(
        string repoPath,
        string worktreePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["worktree", "lock", worktreePath],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task UnlockAsync(
        string repoPath,
        string worktreePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["worktree", "unlock", worktreePath],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <returns>The backups of the detached HEADs that no ref contains.</returns>
    public async Task<IReadOnlyList<RewriteBackup>> PruneAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var rewriteOps = new RewriteOps(_runner);
        var backups = new List<RewriteBackup>();
        var heads = await ReadLostPruneHeadsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            foreach (var worktree in heads)
            {
                backups.Add(await rewriteOps
                    .CreateRefBackupAsync(repoPath, BackupKind.Branch, worktree.HeadSha, DetachedBackupName(worktree.Path), CancellationToken.None)
                    .ConfigureAwait(false));
            }

            await _runner.RunAsync(
                repoPath,
                ["worktree", "prune"],
                cancellationToken: backups.Count == 0 ? cancellationToken : CancellationToken.None,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (GitException) when (backups.Count > 0)
        {
            // A backup that stays would hide the commits from the next question. git can fail halfway, so keep the
            // backup of a worktree that is already gone.
            var left = await ListAsync(repoPath, CancellationToken.None).ConfigureAwait(false);
            foreach (var backup in backups.Where(backup => left.Any(worktree => worktree is { IsPrunable: true, Branch: null } && worktree.HeadSha == backup.Sha)))
            {
                await rewriteOps.DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }

        return backups;
    }

    public async Task<bool> IsBranchMergedAsync(
        string repoPath,
        string branchName,
        string baseBranch,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName) || string.IsNullOrWhiteSpace(baseBranch))
        {
            return false;
        }

        if (string.Equals(branchName, baseBranch, StringComparison.Ordinal))
        {
            return true;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["branch", "--merged", baseBranch, "--format=%(refname:short)"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return false;
        }

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Any(line => string.Equals(line, branchName, StringComparison.Ordinal));
    }

    public async Task<IReadOnlyList<DiffFile>> ReadBranchDiffAsync(
        string repoPath,
        string baseBranch,
        string branchName,
        int? maxFileBytes = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default)
    {
        return await new DiffParser(_runner).ReadFilesAsync(
            repoPath,
            ["diff", .. DiffArgs.Patch, .. DiffArgs.Whitespace(whitespace), "-M", $"{baseBranch}...{branchName}"],
            whitespace,
            maxFileBytes,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> GetGitDirAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            worktreePath,
            ["rev-parse", "--git-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var value = result.StandardOutput.Trim();
        return Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(worktreePath, value));
    }

    public Task<string> GetMetadataPathAsync(string worktreePath, CancellationToken cancellationToken = default) =>
        GetMetadataPathCoreAsync(worktreePath, cancellationToken);

    private async Task<string> GetMetadataPathCoreAsync(string worktreePath, CancellationToken cancellationToken)
    {
        var gitDir = await GetGitDirAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        return Path.Combine(gitDir, "woodpile.json");
    }

    // A missing file means no labels. A read error throws, so that no caller writes empty labels over the file.
    public async Task<WorktreeMetadata> ReadMetadataAsync(
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        var path = await GetMetadataPathAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        return await ReadMetadataFileAsync(path, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<WorktreeMetadata> ReadMetadataFileAsync(string path, CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new WorktreeMetadata();
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return new WorktreeMetadata();
        }

        WorktreeMetadata metadata;
        try
        {
            metadata = JsonSerializer.Deserialize(json, WorktreeMetadataJsonContext.Default.WorktreeMetadata)
                ?? new WorktreeMetadata();
        }
        catch (JsonException exception)
        {
            throw new IOException($"Cannot read the worktree labels. The file is not valid JSON: {path}", exception);
        }

        metadata.Agent ??= string.Empty;
        metadata.Task ??= string.Empty;
        metadata.Note ??= string.Empty;
        metadata.Status ??= string.Empty;
        metadata.StatusAt ??= string.Empty;
        metadata.CreatedAt ??= string.Empty;
        return metadata;
    }

    public async Task WriteMetadataAsync(
        string worktreePath,
        WorktreeMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var path = await GetMetadataPathAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        await WithMetadataLockAsync(
            path,
            async () =>
            {
                await WriteMetadataFileAsync(path, metadata, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteMetadataFileAsync(string path, WorktreeMetadata metadata, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(metadata, WorktreeMetadataJsonContext.Default.WorktreeMetadata);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, json + Environment.NewLine, TextEncodings.Utf8NoBom, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public async Task<WorktreeMetadata> UpdateMetadataAsync(
        string worktreePath,
        WorktreeMetadata original,
        WorktreeMetadata edited,
        CancellationToken cancellationToken = default)
    {
        var path = await GetMetadataPathAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        return await WithMetadataLockAsync(
            path,
            async () =>
            {
                // The file can change while the dialog is open, so only the fields that the user changed replace it.
                var current = await ReadMetadataFileAsync(path, cancellationToken).ConfigureAwait(false);
                if (IsEdited(original.Agent, edited.Agent))
                {
                    current.Agent = edited.Agent;
                }

                if (IsEdited(original.Task, edited.Task))
                {
                    current.Task = edited.Task;
                }

                if (IsEdited(original.Note, edited.Note))
                {
                    current.Note = edited.Note;
                }

                if (IsEdited(original.Status, edited.Status))
                {
                    current.Status = edited.Status;
                    current.StatusAt = edited.StatusAt;
                }

                await WriteMetadataFileAsync(path, current, cancellationToken).ConfigureAwait(false);
                return current;
            },
            cancellationToken).ConfigureAwait(false);
    }

    // The dialog trims its single-line fields, so a trimmed old value is not an edit.
    private static bool IsEdited(string before, string after) => after != before && after != before.Trim();

    public async Task<WorktreeMetadata> UpdateStatusAsync(
        string worktreePath,
        string status,
        CancellationToken cancellationToken = default)
    {
        var path = await GetMetadataPathAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        return await WithMetadataLockAsync(
            path,
            async () =>
            {
                var metadata = await ReadMetadataFileAsync(path, cancellationToken).ConfigureAwait(false);
                metadata.Status = status;
                metadata.StatusAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                await WriteMetadataFileAsync(path, metadata, cancellationToken).ConfigureAwait(false);
                return metadata;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> WithMetadataLockAsync<T>(
        string metadataPath,
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(metadataPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var lockPath = metadataPath + ".lock";
        var stream = await AcquireMetadataLockAsync(lockPath, cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            ReleaseMetadataLock(lockPath, stream);
        }
    }

    private async Task<FileStream> AcquireMetadataLockAsync(string lockPath, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (stream.Length == 0)
                {
                    return stream;
                }

                // Unix only: the holder deleted this file after we opened it, so its lock protects nothing.
                stream.Dispose();
            }
            // While the previous holder deletes the lock file, Windows can briefly report access denied.
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (Stopwatch.GetElapsedTime(started) >= MetadataLockTimeout)
                {
                    throw new IOException($"Timed out waiting for the worktree labels lock: {lockPath}", exception);
                }
            }

            MetadataLockBusy?.Invoke();
            await Task.Delay(MetadataLockRetryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void ReleaseMetadataLock(string lockPath, FileStream stream)
    {
        if (OperatingSystem.IsWindows())
        {
            stream.Dispose();
            TryDeleteLockFile(lockPath);
        }
        else
        {
            // Unlink before closing: on Unix a holder that created a new lock file must not lose it to this delete.
            // A waiter can already have the unlinked file open. The byte tells it to open the new one.
            if (TryDeleteLockFile(lockPath))
            {
                stream.WriteByte(1);
            }

            stream.Dispose();
        }
    }

    private static bool TryDeleteLockFile(string lockPath)
    {
        try
        {
            File.Delete(lockPath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<DateTimeOffset?> GetInitialActivityAsync(
        string worktreePath,
        IReadOnlyList<FileChange> changes,
        CancellationToken cancellationToken = default)
    {
        var newest = await Task.Run(
            () => FindNewestWriteTimeUtc(worktreePath, changes, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (newest is not null)
        {
            return new DateTimeOffset(newest.Value, TimeSpan.Zero);
        }

        DateTimeOffset? commitTime = null;
        var result = await _runner.RunAsync(
            worktreePath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-1", "--format=%ct"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0
            && long.TryParse(result.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            commitTime = DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(
                seconds,
                DateTimeOffset.MinValue.ToUnixTimeSeconds(),
                DateTimeOffset.MaxValue.ToUnixTimeSeconds()));
        }

        try
        {
            var createdAt = new DateTimeOffset(Directory.GetCreationTimeUtc(worktreePath), TimeSpan.Zero);
            if (createdAt > DateTimeOffset.UnixEpoch && (commitTime is null || createdAt > commitTime.Value))
            {
                return createdAt;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return commitTime;
    }

    private DateTime? FindNewestWriteTimeUtc(
        string worktreePath,
        IReadOnlyList<FileChange> changes,
        CancellationToken cancellationToken)
    {
        DateTime? newest = null;
        var examined = 0;
        foreach (var change in changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = change.Path
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            var fullPath = Path.Combine(worktreePath, relative);
            try
            {
                if (File.Exists(fullPath))
                {
                    newest = MaxWriteTime(newest, fullPath);
                    examined++;
                    if (examined >= _maxInitialActivityFiles)
                    {
                        return newest;
                    }
                }
                else if (Directory.Exists(fullPath))
                {
                    foreach (var file in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        newest = MaxWriteTime(newest, file);
                        examined++;
                        if (examined >= _maxInitialActivityFiles)
                        {
                            return newest;
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return newest;
    }

    private static DateTime MaxWriteTime(DateTime? newest, string path)
    {
        var writeTime = File.GetLastWriteTimeUtc(path);
        return newest is null || writeTime > newest ? writeTime : newest.Value;
    }

    public async Task SetBranchDescriptionAsync(
        string worktreePath,
        string? branchName,
        string description,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return;
        }

        await _runner.RunAsync(
            worktreePath,
            ["config", $"branch.{branchName}.description", description],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
