using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds if a commit is already on a branch of any remote.</summary>
public sealed class PublishedCheck
{
    private readonly GitRunner _runner;

    public PublishedCheck(GitRunner runner)
    {
        _runner = runner;
    }

    /// <exception cref="GitException">Git cannot answer. Do not read this as "not published".</exception>
    public async Task<bool> IsPublishedAsync(string repoPath, string revision, CancellationToken cancellationToken = default)
    {
        // "branch -r --contains" walks the history again for each remote branch. These commands walk it once.
        if (!await FindsCommitAsync(repoPath, [revision, "--not", "--remotes"], cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // The first walk goes by commit date, and a commit with a wrong date can end it too early.
        // This one looks for a remote commit on top of the revision, and wrong dates do not stop it.
        return await FindsCommitAsync(repoPath, ["--ancestry-path", "--remotes", "--not", revision], cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> FindsCommitAsync(string repoPath, string[] range, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--max-count=1", .. range, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(result.StandardOutput);
    }
}
