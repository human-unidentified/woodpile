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
        await new HiddenEditCheck(_runner).ForStashAsync(repoPath, cancellationToken).ConfigureAwait(false);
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
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["stash", "show", "-p", ..DiffArgs.Patch, "--include-untracked", stashId],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return DiffParser.Parse(result.StandardOutput);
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
            try
            {
                await _runner.RunAsync(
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
                    new GitOptions { BackgroundRead = true, ThrowOnError = false },
                    cancellationToken: CancellationToken.None).ConfigureAwait(false);
                if (current.StandardOutput.Trim() == backup.Sha)
                {
                    await new RewriteOps(_runner)
                        .DeleteBackupAsync(repoPath, backup.RefName, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }
        }
        finally
        {
            indexLock.Dispose();
            TryDeleteFile(indexLockPath);
        }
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
