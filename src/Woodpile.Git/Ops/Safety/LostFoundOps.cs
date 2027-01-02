using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds commits and stashes that nothing in the repository keeps. The search changes nothing.</summary>
public sealed class LostFoundOps(GitRunner runner)
{
    public const int ListLimit = 200;

    private const int ReflogLimit = 5000;
    private const int WalkLimit = 20000;

    public async Task<LostFoundList> ReadAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var fsckTask = ReadAnyAsync(
            repoPath,
            ["fsck", "--no-reflogs", "--dangling", "--connectivity-only", "--no-progress"],
            input: null,
            cancellationToken);
        // In a repository without a commit git has no HEAD to read, so an error here is no problem.
        var reflogTask = ReadAnyAsync(
            repoPath,
            ["log", "-g", "-z", "--no-show-signature", "--encoding=UTF-8", "--date=unix", "-n", ReflogLimit.ToString(CultureInfo.InvariantCulture), LostFoundParser.ReflogFormat, "HEAD", "--branches", "--"],
            input: null,
            cancellationToken);
        var stashTask = new StashOps(runner).ListAsync(repoPath, cancellationToken);
        await Task.WhenAll(fsckTask, reflogTask, stashTask).ConfigureAwait(false);

        var fsck = await fsckTask.ConfigureAwait(false);
        var reflog = LostFoundParser.ParseReflog((await reflogTask.ConfigureAwait(false)).StandardOutput);
        var candidates = LostFoundParser.ParseFsck(fsck.StandardOutput).Concat(reflog.Keys).Distinct(StringComparer.Ordinal).ToList();
        if (candidates.Count == 0)
        {
            return new LostFoundList([], 0, [], 0, IsIncomplete: fsck.ExitCode != 0);
        }

        var input = new StringBuilder();
        foreach (var sha in candidates)
        {
            input.Append(sha).Append('\n');
        }

        // Only the reflog keeps the stashes below the newest one.
        foreach (var stash in await stashTask.ConfigureAwait(false))
        {
            input.Append('^').Append(stash.Sha).Append('\n');
        }

        // The user does not see what only a snapshot keeps, so a snapshot does not make a commit reachable here.
        var walk = await ReadAnyAsync(
            repoPath,
            ["log", "-z", "--no-show-signature", "--encoding=UTF-8", "--ignore-missing", "-n", WalkLimit.ToString(CultureInfo.InvariantCulture), LostFoundParser.CommitFormat, "--stdin", "--not", $"--exclude={SnapshotOps.SnapshotPrefix}*", "--all"],
            input.ToString(),
            cancellationToken).ConfigureAwait(false);
        return LostFoundParser.Build(
            LostFoundParser.ParseCommits(walk.StandardOutput),
            reflog,
            ListLimit,
            isIncomplete: fsck.ExitCode != 0 || walk.ExitCode != 0);
    }

    /// <summary>Adds the commit to the stash list again. It does not change the files, the index or HEAD.</summary>
    public async Task RestoreStashAsync(string repoPath, LostCommit stash, CancellationToken cancellationToken = default)
    {
        var indexParent = (await runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", $"{stash.Sha}^2^1"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        var head = (await runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", $"{stash.Sha}^1"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        if (head.Length == 0 || indexParent != head)
        {
            throw new InvalidOperationException("This stash is not in the repository any more, or it is not a stash.");
        }

        var entries = await new StashOps(runner).ListAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (entries.Any(entry => entry.Sha == stash.Sha))
        {
            throw new InvalidOperationException("This stash is already in the stash list.");
        }

        await runner.RunAsync(
            repoPath,
            ["stash", "store", "-m", stash.Subject, stash.Sha],
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private Task<GitResult> ReadAnyAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        string? input,
        CancellationToken cancellationToken) =>
        runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, StandardInput = input },
            cancellationToken: cancellationToken);
}
