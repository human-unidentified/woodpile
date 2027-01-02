using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Ops;

/// <summary>Runs an edit of several commits as one "git rebase -i".</summary>
public sealed class RebasePlanOps
{
    public const string TodoVariable = "WOODPILE_REBASE_TODO";
    public const string EditorMode = "--seq-replace";
    public const string ShallowMessage = "The clone is shallow, and the oldest commit here cannot be rewritten. Fetch the full history first.";

    private readonly GitRunner _runner;

    public RebasePlanOps(GitRunner runner)
    {
        _runner = runner;
    }

    // Test seam (InternalsVisibleTo): another program adds a commit after the last check.
    internal Action? BeforeRebaseForTests { get; set; }

    /// <remarks>Published commits are allowed. The caller warns about the force push.</remarks>
    public async Task<RewriteOperationResult> RunAsync(
        string repoPath,
        RebasePlan plan,
        string executablePath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var rewrite = new RewriteOps(_runner);
        if (await rewrite.ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } unfinished)
        {
            throw new InvalidOperationException(unfinished);
        }

        // The oldest commit of a shallow clone only looks like a root. A rewrite would cut it off from its real parent.
        if (plan.BaseSha is null && await new LastModifiedOps(_runner).IsShallowAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(ShallowMessage);
        }

        var commits = await ReadRangeAsync(repoPath, plan.BaseSha, cancellationToken).ConfigureAwait(false);
        if (RebaseTodoWriter.Validate(plan, commits) is { } invalid)
        {
            throw new InvalidOperationException(invalid);
        }

        if (await ReadMessageBlockAsync(repoPath, plan.BaseSha, cancellationToken).ConfigureAwait(false) is { } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        await new OverwriteCheck(_runner).ForHistoryEditAsync(repoPath, commits[^1], plan.BaseSha is null, cancellationToken).ConfigureAwait(false);
        await new StashLossCheck(_runner).ForStashAsync(repoPath, includeUntracked: false, autostash: true, cancellationToken).ConfigureAwait(false);

        var directory = Path.Combine(await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false), "woodpile", "rebase");
        var todo = RebaseTodoWriter.Build(plan, directory);
        DeleteFolder(directory);
        Directory.CreateDirectory(directory);
        foreach (var (path, text) in todo.MessageFiles)
        {
            await File.WriteAllTextAsync(path, text, TextEncodings.Utf8NoBom, cancellationToken).ConfigureAwait(false);
        }

        var todoPath = Path.Combine(directory, "todo");
        await File.WriteAllTextAsync(todoPath, todo.Text, TextEncodings.Utf8NoBom, cancellationToken).ConfigureAwait(false);

        var backup = await rewrite.CreateBackupAsync(repoPath, null, cancellationToken).ConfigureAwait(false);
        BeforeRebaseForTests?.Invoke();
        var arguments = new List<string>
        {
            "-c", "commit.cleanup=whitespace",
            "-c", "rebase.abbreviateCommands=false",
            // The plan replaces the todo, so git could not move other branches to the right commits.
            "-c", "rebase.updateRefs=false",
            "rebase", "-i", "--autostash", "--no-autosquash", "--no-rebase-merges",
            // Without it, a commit whose changes are already there stops the rebase, and Continue drops it.
            "--empty=keep",
            // Without it, Continue after a failed hook goes on without the new message.
            "--reschedule-failed-exec",
            plan.BaseSha ?? "--root",
        };
        var environment = new Dictionary<string, string>
        {
            ["GIT_SEQUENCE_EDITOR"] = RewriteOps.FormatEditorCommand(executablePath, EditorMode),
            ["GIT_EDITOR"] = "true",
            [TodoVariable] = todoPath,
        };

        // A kill in the middle would leave a half-done rebase, so the rebase itself cannot be canceled.
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false, AdditionalEnvironment = environment },
            cancellationToken: CancellationToken.None,
            onOutput: onOutput).ConfigureAwait(false);
        var stopped = false;
        if (result.ExitCode != 0)
        {
            var state = await new StatusParser(_runner).ReadStateAsync(repoPath, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            if (state != RepoState.Rebasing)
            {
                DeleteFolder(directory);
                throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
            }

            stopped = true;
        }

        // A stopped rebase reads the messages when the user continues it.
        if (!stopped)
        {
            DeleteFolder(directory);
        }

        var head = await _runner.RunAsync(
            repoPath, ["rev-parse", "HEAD"], new GitOptions { BackgroundRead = true }, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        return new RewriteOperationResult(backup, head.StandardOutput.Trim(), stopped)
        {
            AutostashConflictMessage = stopped ? null : RewriteOps.ReadAutostashConflictMessage(result),
        };
    }

    /// <returns>The commits after the base, the newest first.</returns>
    private async Task<IReadOnlyList<string>> ReadRangeAsync(string repoPath, string? baseSha, CancellationToken cancellationToken)
    {
        if (baseSha is not null)
        {
            var ancestor = await _runner.RunAsync(
                repoPath,
                ["merge-base", "--is-ancestor", baseSha, "HEAD"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (ancestor.ExitCode != 0)
            {
                throw new InvalidOperationException("The commits of the branch changed. Open the window again.");
            }
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--topo-order", "--parents", baseSha is null ? "HEAD" : $"{baseSha}..HEAD", "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        // "<commit> <parent> <parent>..."
        var commits = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' '))
            .ToList();
        return commits.Any(ids => ids.Length > 2)
            ? throw new InvalidOperationException("Merge commits cannot be rewritten.")
            : commits.Select(ids => ids[0]).ToList();
    }

    private async Task<string?> ReadMessageBlockAsync(string repoPath, string? baseSha, CancellationToken cancellationToken)
    {
        using var log = new MemoryStream();
        await _runner.RunToStreamAsync(
            repoPath,
            ["log", "--no-show-signature", "--encoding=UTF-8", RewrittenMessages.LogFormat, baseSha is null ? "HEAD" : $"{baseSha}..HEAD", "--"],
            log,
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        var ownEncoding = await new StoredMessageReader(_runner).ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return RewrittenMessages.Read(log.ToArray(), ownEncoding).BlockedReason;
    }

    private async Task<string> ReadGitDirAsync(string repoPath, CancellationToken cancellationToken) =>
        (await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--absolute-git-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();

    private static void DeleteFolder(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next plan writes over the files.
        }
    }
}
