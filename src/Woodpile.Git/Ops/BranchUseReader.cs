using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds a use of a branch that makes it unsafe to delete.</summary>
internal sealed class BranchUseReader
{
    private readonly GitRunner _runner;

    public BranchUseReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <returns>The end of a sentence about the branch, such as "is checked out in worktree '...'", or null.</returns>
    public async Task<string?> FindUseAsync(string repoPath, string branchName, CancellationToken cancellationToken)
    {
        // On such a repository "git switch Topic" checks out "topic", and git does not see that they are one branch.
        var ignoreCase = await _runner.RunAsync(
            repoPath,
            ["config", "--type=bool", "--default=false", "--get", "core.ignorecase"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var names = ignoreCase.StandardOutput.Trim() == "true" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        var worktrees = await new WorktreeParser(_runner).ReadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (worktrees.FirstOrDefault(worktree => names.Equals(worktree.Branch, branchName)) is { } checkedOut)
        {
            return $"is checked out in worktree '{checkedOut.Path}'";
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
            if (await FindOperationAsync(commonDir, branchName, names, cancellationToken).ConfigureAwait(false) is { } mainOperation)
            {
                var path = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? commonDir;
                return $"is used by a {mainOperation} in worktree '{path}'";
            }

            var linked = Path.Combine(commonDir, "worktrees");
            foreach (var gitDir in Directory.Exists(linked) ? Directory.GetDirectories(linked) : [])
            {
                if (await FindOperationAsync(gitDir, branchName, names, cancellationToken).ConfigureAwait(false) is { } operation)
                {
                    var gitFile = (await ReadLinesAsync(Path.Combine(gitDir, "gitdir"), cancellationToken).ConfigureAwait(false))[0];
                    var path = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(gitDir, gitFile))) ?? gitDir;
                    return $"is used by a {operation} in worktree '{path}'";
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

    private static async Task<string?> FindOperationAsync(string gitDir, string branchName, StringComparer names, CancellationToken cancellationToken)
    {
        var refName = $"refs/heads/{branchName}";
        foreach (var file in new[] { "rebase-merge/head-name", "rebase-merge/update-refs", "rebase-apply/head-name" })
        {
            if ((await ReadLinesAsync(Path.Combine(gitDir, file), cancellationToken).ConfigureAwait(false)).Contains(refName, names))
            {
                return "rebase";
            }
        }

        // Git ignores a BISECT_START that is left without the log.
        if (!File.Exists(Path.Combine(gitDir, "BISECT_LOG")))
        {
            return null;
        }

        var bisectStart = (await ReadLinesAsync(Path.Combine(gitDir, "BISECT_START"), cancellationToken).ConfigureAwait(false))[0];
        return names.Equals(bisectStart, branchName) || names.Equals(bisectStart, refName) ? "bisect" : null;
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
