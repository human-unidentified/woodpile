using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

internal static class MergeExitCheck
{
    // Git exits with 1 both for a merge that stopped on conflicts and for one it refused to start.
    // Only a repository state of Merging or Rebasing proves that the operation really started.
    public static async Task ThrowUnlessStartedAsync(
        GitRunner runner,
        string repoPath,
        IReadOnlyList<string> arguments,
        GitResult result,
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
        }

        throw new GitException(runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }
}
