using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

internal static class MergeExitCheck
{
    // Git exits with 1 both for a merge that stopped on conflicts and for one it refused to start.
    // Only a repository state of Merging or Rebasing proves that the operation really started.
    // Callers pass CancellationToken.None. The check runs after a git write and must not lose its result.
    public static async Task ThrowUnlessStartedAsync(
        GitRunner runner,
        string repoPath,
        IReadOnlyList<string> arguments,
        GitResult result,
        bool allowUnmergedIndex,
        CancellationToken cancellationToken)
    {
        if (result.ExitCode == 0)
        {
            return;
        }

        if (result.ExitCode == 1)
        {
            var state = await new StatusParser(runner).ReadStateAsync(repoPath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (state is RepoState.Merging or RepoState.Rebasing)
            {
                return;
            }

            // A squash merge with conflicts has no merge state. It leaves unmerged files in the index.
            if (allowUnmergedIndex && await HasUnmergedFilesAsync(runner, repoPath, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }

        throw new GitException(runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }

    private static async Task<bool> HasUnmergedFilesAsync(GitRunner runner, string repoPath, CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(
            repoPath,
            ["ls-files", "--unmerged"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Length > 0;
    }
}
