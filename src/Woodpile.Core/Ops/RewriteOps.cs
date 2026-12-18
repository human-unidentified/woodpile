using System.Globalization;
using Woodpile.Core.Git;
using Woodpile.Core.Model;

namespace Woodpile.Core.Ops;

public sealed class RewriteOps
{
    public const string BackupPrefix = "refs/woodpile/backup/";

    private readonly GitRunner _runner;

    public RewriteOps(GitRunner runner)
    {
        _runner = runner;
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
            cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        var subjectResult = await _runner.RunAsync(
            repoPath,
            ["log", "-1", "--format=%s", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
        var subject = subjectResult.StandardOutput.Trim();

        var branch = branchName;
        if (string.IsNullOrWhiteSpace(branch))
        {
            var symbolic = await _runner.RunAsync(
                repoPath,
                ["symbolic-ref", "--short", "-q", "HEAD"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken).ConfigureAwait(false);
            branch = symbolic.ExitCode == 0 ? symbolic.StandardOutput.Trim() : "detached";
        }

        if (string.IsNullOrWhiteSpace(branch))
        {
            branch = "detached";
        }

        var safeBranch = branch.Replace('/', '-').Replace('\\', '-');
        var now = DateTimeOffset.Now;
        var timestamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var baseRef = $"{BackupPrefix}{timestamp}-{safeBranch}";
        var refName = baseRef;
        var suffix = 2;
        while (await RefExistsAsync(repoPath, refName, cancellationToken).ConfigureAwait(false))
        {
            refName = $"{baseRef}-{suffix}";
            suffix++;
        }

        await _runner.RunAsync(
            repoPath,
            ["update-ref", refName, headSha],
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return new RewriteBackup(refName, headSha, now, branch, subject);
    }

    public async Task<IReadOnlyList<RewriteBackup>> ListBackupsAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["for-each-ref", "--format=%(refname)%00%(objectname)%00%(subject)", BackupPrefix],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);

        var backups = new List<RewriteBackup>();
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

            var refName = fields[0];
            var sha = fields[1];
            var subject = fields[2];
            ParseBackupName(refName, DateTimeOffset.Now, out var createdAt, out var branch);
            backups.Add(new RewriteBackup(refName, sha, createdAt, branch, subject));
        }

        return backups
            .OrderByDescending(backup => backup.CreatedAt)
            .ThenByDescending(backup => backup.RefName, StringComparer.Ordinal)
            .ToList();
    }

    public async Task UndoBackupAsync(
        string repoPath,
        string backupRef,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        EnsureBackupRef(backupRef);
        await _runner.RunAsync(
            repoPath,
            ["reset", "--hard", backupRef],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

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

    public async Task<int> PruneOldBackupsAsync(
        string repoPath,
        TimeSpan? maxAge = null,
        CancellationToken cancellationToken = default)
    {
        var age = maxAge ?? TimeSpan.FromDays(30);
        var cutoff = DateTimeOffset.Now - age;
        var backups = await ListBackupsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var deleted = 0;
        foreach (var backup in backups.Where(backup => backup.CreatedAt < cutoff))
        {
            await DeleteBackupAsync(repoPath, backup.RefName, cancellationToken).ConfigureAwait(false);
            deleted++;
        }

        return deleted;
    }

    private async Task<bool> RefExistsAsync(
        string repoPath,
        string refName,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show-ref", "--verify", "--quiet", refName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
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
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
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

        var remote = await _runner.RunAsync(
            repoPath,
            ["branch", "-r", "--contains", sha],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
        if (remote.ExitCode == 0 && remote.StandardOutput.Trim().Length > 0)
        {
            return new RewriteEligibility(false, "Commit is already published to a remote.", isRoot);
        }

        var merges = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--merges", $"{sha}..HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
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
            cancellationToken).ConfigureAwait(false);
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
