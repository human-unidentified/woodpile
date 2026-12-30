using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds the worktree that makes "git branch -D" refuse a branch.</summary>
internal sealed class BranchUseReader
{
    private readonly GitRunner _runner;

    public BranchUseReader(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<string?> FindWorktreeAsync(string repoPath, string branchName, CancellationToken cancellationToken)
    {
        var worktrees = await new WorktreeParser(_runner).ReadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (worktrees.FirstOrDefault(worktree => worktree.Branch == branchName) is { } checkedOut)
        {
            return checkedOut.Path;
        }

        // During a rebase or a bisect HEAD is detached, and only the state files name the branch.
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-common-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var commonDir = Path.GetFullPath(Path.Combine(repoPath, WorktreeLossReader.RemoveLineTerminator(result.StandardOutput)));
        try
        {
            if (await IsInStateFilesAsync(commonDir, branchName, cancellationToken).ConfigureAwait(false))
            {
                return worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? commonDir;
            }

            var linked = Path.Combine(commonDir, "worktrees");
            foreach (var gitDir in Directory.Exists(linked) ? Directory.GetDirectories(linked) : [])
            {
                if (await IsInStateFilesAsync(gitDir, branchName, cancellationToken).ConfigureAwait(false))
                {
                    var gitFile = (await ReadLinesAsync(Path.Combine(gitDir, "gitdir"), cancellationToken).ConfigureAwait(false))[0];
                    return Path.GetDirectoryName(Path.GetFullPath(Path.Combine(gitDir, gitFile))) ?? gitDir;
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Could not check if a worktree uses branch '{branchName}'. It was not deleted.", exception);
        }
    }

    private static async Task<bool> IsInStateFilesAsync(string gitDir, string branchName, CancellationToken cancellationToken)
    {
        var refName = $"refs/heads/{branchName}";
        foreach (var file in new[] { "rebase-merge/head-name", "rebase-merge/update-refs", "rebase-apply/head-name" })
        {
            if ((await ReadLinesAsync(Path.Combine(gitDir, file), cancellationToken).ConfigureAwait(false)).Contains(refName))
            {
                return true;
            }
        }

        var bisectStart = (await ReadLinesAsync(Path.Combine(gitDir, "BISECT_START"), cancellationToken).ConfigureAwait(false))[0];
        return bisectStart == branchName || bisectStart == refName;
    }

    private static async Task<string[]> ReadLinesAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return (await StateFile.ReadAsync(path, cancellationToken).ConfigureAwait(false)).Split('\n', StringSplitOptions.TrimEntries);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return [string.Empty];
        }
    }
}
