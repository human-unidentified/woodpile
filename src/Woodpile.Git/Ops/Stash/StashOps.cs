using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class StashOps
{
    private readonly GitRunner _runner;

    public StashOps(GitRunner runner)
    {
        _runner = runner;
    }

    // Test seam (InternalsVisibleTo): runs after the backup and before the drop.
    internal Func<CancellationToken, Task>? AfterBackupBeforeDropForTests { get; set; }

    // Test seam: runs after the last check of the entry and before the drop.
    internal Action? AfterVerifyBeforeDropForTests { get; set; }

    public async Task<IReadOnlyList<StashEntry>> ListAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["stash", "list", "-z", "--format=%gd%x1f%gs%x1f%at%x1f%H"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return StashParser.ParseList(result.StandardOutput);
    }

    public async Task CreateAsync(
        string repoPath,
        string? message = null,
        bool includeUntracked = false,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "stash", "push" };
        if (includeUntracked)
        {
            arguments.Add("-u");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            arguments.Add("-m");
            arguments.Add(message.Trim());
        }

        await new StashLossCheck(_runner).ForStashAsync(repoPath, includeUntracked, autostash: false, cancellationToken).ConfigureAwait(false);
        await new HiddenEditCheck(_runner).ForHardResetAsync(repoPath, cancellationToken).ConfigureAwait(false);
        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions
            {
                // git stash internally matches pathspecs, so literal pathspecs break -u.
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DiffFile>> ReadDiffAsync(
        string repoPath,
        string stashId,
        int? maxFileBytes = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default)
    {
        return await new DiffParser(_runner).ReadFilesAsync(
            repoPath,
            ["stash", "show", "-p", .. DiffArgs.Patch, .. DiffArgs.Whitespace(whitespace), "--include-untracked", stashId],
            whitespace,
            maxFileBytes,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The changed files of a stash and its untracked files. Submodules are left out.</summary>
    public async Task<IReadOnlyList<StashFile>> ReadFilesAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        var files = new SortedDictionary<string, StashFile>(StringComparer.Ordinal);
        var tracked = await _runner.RunAsync(
            repoPath,
            ["diff-tree", "-r", "-z", "--no-renames", $"{sha}^1", sha, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var fields = tracked.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        // ":<old mode> <new mode> <old sha> <new sha> <letter>" NUL "<path>" NUL
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            var header = fields[i][1..].Split(' ');
            if (header[0] == "160000" || header[1] == "160000")
            {
                continue;
            }

            var status = header[4] switch
            {
                "A" => FileChangeStatus.Added,
                "D" => FileChangeStatus.Deleted,
                "T" => FileChangeStatus.TypeChanged,
                _ => FileChangeStatus.Modified,
            };
            files[fields[i + 1]] = new StashFile(fields[i + 1], status, sha);
        }

        var third = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "--quiet", $"{sha}^3"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (third.ExitCode == 0)
        {
            var source = third.StandardOutput.Trim();
            var untracked = await _runner.RunAsync(
                repoPath,
                ["ls-tree", "-r", "-z", "--full-tree", source],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            foreach (var line in untracked.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var path = line[(line.IndexOf('\t') + 1)..];
                files[path] = new StashFile(path, FileChangeStatus.Untracked, source);
            }
        }

        return [.. files.Values];
    }

    public static bool IsOnDisk(string repoPath, string path)
    {
        var full = DiscardOps.ToFullPath(repoPath, path);
        return File.Exists(full) || new FileInfo(full).LinkTarget is not null;
    }

    /// <summary>Writes one file of a stash into the working copy. The index and the stash stay as they are.</summary>
    /// <param name="replace">The user agreed to replace the file on disk. It is backed up first.</param>
    public async Task RestoreFileAsync(
        string repoPath,
        string stashRef,
        string expectedSha,
        StashFile file,
        bool replace,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (file.Status == FileChangeStatus.Deleted)
        {
            throw new InvalidOperationException("Nothing was restored. This file is deleted in the stash.");
        }

        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        var rewrite = new RewriteOps(_runner);
        if (await rewrite.ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        if (DiscardCopyOps.FindAnotherNameOnWindows([file.Path]) is not null)
        {
            throw new InvalidOperationException($"Nothing was restored. Windows reads the name '{file.Path}' as another file.");
        }

        var gitlinks = await rewrite.ReadGitlinksAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (RewriteOps.FindRestoreObstacle(repoPath, [new RewriteOps.BackupEntry(file.Path, "100644", file.Source)], gitlinks) is { } obstacle)
        {
            throw new InvalidOperationException(obstacle);
        }

        if (!replace && IsOnDisk(repoPath, file.Path))
        {
            throw new InvalidOperationException($"Nothing was restored. '{file.Path}' is on disk now. Try again.");
        }

        var backup = await rewrite.CreateDiscardBackupAsync(repoPath, [file.Path], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await _runner.RunAsync(
                repoPath,
                ["restore", $"--source={file.Source}", "--worktree", "--", file.Path],
                cancellationToken: CancellationToken.None,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (GitException exception) when (backup is not null)
        {
            throw new InvalidOperationException(
                $"The file was not restored. Its content is in backup {backup.RefName}.",
                exception);
        }
    }

    public async Task<GitResult> ApplyAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        await new OverwriteCheck(_runner).ForStashAsync(repoPath, stashRef, cancellationToken).ConfigureAwait(false);
        return await RunApplyCommandAsync(repoPath, ["stash", "apply", stashRef], onOutput, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitResult> PopAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        await new OverwriteCheck(_runner).ForStashAsync(repoPath, stashRef, cancellationToken).ConfigureAwait(false);
        return await RunApplyCommandAsync(repoPath, ["stash", "pop", stashRef], onOutput, cancellationToken).ConfigureAwait(false);
    }

    public async Task DropAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        var indexLockPath = await GetIndexLockPathAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var indexLock = AcquireIndexLock(indexLockPath);
        try
        {
            await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
            var backup = await BackUpStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
            if (backup is null)
            {
                throw new InvalidOperationException("Stash list changed. Refresh and try again.");
            }

            // The index lock stops external stash pushes from shifting the selector while we verify and drop.
            if (AfterBackupBeforeDropForTests is { } afterBackup)
            {
                await afterBackup(cancellationToken).ConfigureAwait(false);
            }

            await VerifyStashAsync(repoPath, stashRef, backup.Sha, CancellationToken.None).ConfigureAwait(false);
            AfterVerifyBeforeDropForTests?.Invoke();
            GitResult drop;
            try
            {
                drop = await _runner.RunAsync(
                    repoPath,
                    ["stash", "drop", stashRef],
                    cancellationToken: CancellationToken.None,
                    onOutput: onOutput).ConfigureAwait(false);
            }
            catch (GitException)
            {
                // The backup is extra only while the entry still holds the same commit.
                var current = await _runner.RunAsync(
                    repoPath,
                    ["rev-parse", "--verify", "--quiet", stashRef],
                    new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                    cancellationToken: CancellationToken.None).ConfigureAwait(false);
                if (current.StandardOutput.Trim() == backup.Sha)
                {
                    await new RewriteOps(_runner)
                        .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }

            // "git stash store" takes no index lock, so another entry can have moved to this selector.
            // "Dropped <selector> (<sha>)"
            var dropped = drop.StandardOutput.TrimEnd().TrimEnd(')').Split('(')[^1];
            if (!string.Equals(dropped, backup.Sha, StringComparison.OrdinalIgnoreCase))
            {
                await PutBackAsync(repoPath, dropped).ConfigureAwait(false);
                // Another tool can have dropped the entry. Then the backup is the only copy.
                if ((await ListAsync(repoPath, CancellationToken.None).ConfigureAwait(false)).Any(entry => entry.Sha == backup.Sha))
                {
                    await new RewriteOps(_runner)
                        .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw new InvalidOperationException("Stash list changed. Refresh and try again.");
            }
        }
        finally
        {
            indexLock.Dispose();
            TryDeleteFile(indexLockPath);
        }
    }

    private async Task PutBackAsync(string repoPath, string sha)
    {
        var subject = (await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-1", "--format=%s", sha, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: CancellationToken.None).ConfigureAwait(false)).StandardOutput.TrimEnd();
        // The backup keeps the commit when the store fails.
        await new RewriteOps(_runner)
            .CreateRefBackupAsync(repoPath, BackupKind.Stash, sha, subject, CancellationToken.None)
            .ConfigureAwait(false);
        await _runner.RunAsync(repoPath, ["stash", "store", "-m", subject, sha], cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);
    }

    private async Task<string> GetIndexLockPathAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-path", "index"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var index = result.StandardOutput.Trim();
        return (Path.IsPathRooted(index) ? index : Path.Combine(repoPath, index)) + ".lock";
    }

    private static FileStream AcquireIndexLock(string lockPath)
    {
        try
        {
            return new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException("Another Git process is using the repository. Try again.", exception);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<RewriteBackup?> BackUpStashAsync(
        string repoPath,
        string stashRef,
        string? expectedSha,
        CancellationToken cancellationToken)
    {
        var entry = await _runner.RunAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", "-g", "-1", "--format=%H%x00%gs", stashRef, "--"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var fields = entry.StandardOutput.Trim().Split('\0');
        // The list can change after VerifyStashAsync, so check the entry that is really read.
        if (expectedSha is not null && !string.Equals(fields[0], expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Stash list changed. Refresh and try again.");
        }

        // Without an entry there is nothing to keep, and git reports the problem itself.
        return entry.ExitCode == 0 && fields.Length == 2
            ? await new RewriteOps(_runner)
                .CreateRefBackupAsync(repoPath, BackupKind.Stash, fields[0], fields[1], cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    private async Task VerifyStashAsync(
        string repoPath,
        string stashRef,
        string? expectedSha,
        CancellationToken cancellationToken)
    {
        if (expectedSha is null)
        {
            return;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", stashRef],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var actualSha = result.StandardOutput.Trim();
        if (result.ExitCode != 0 || !string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Stash list changed. Refresh and try again.");
        }
    }

    private async Task<GitResult> RunApplyCommandAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return result;
        }

        var output = result.StandardOutput + "\n" + result.StandardError;
        if (result.ExitCode == 1 && output.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }
}
