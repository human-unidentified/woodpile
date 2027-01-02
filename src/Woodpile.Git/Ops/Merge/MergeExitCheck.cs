using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

internal static class MergeExitCheck
{
    public static readonly RepoState[] MergeOrRebase = [RepoState.Merging, RepoState.Rebasing];

    // Git exits with 1 both for an operation that stopped on conflicts and for one it refused to start.
    // Only one of the started states (Merging, Rebasing, CherryPicking or Reverting) proves that it really started.
    // Callers pass CancellationToken.None. The check runs after a git write and must not lose its result.
    public static async Task ThrowUnlessStartedAsync(
        GitRunner runner,
        string repoPath,
        IReadOnlyList<string> arguments,
        GitResult result,
        IReadOnlyCollection<RepoState> startedStates,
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
            if (startedStates.Contains(state))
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
