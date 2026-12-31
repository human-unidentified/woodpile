using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class OperationIdentityReader(GitRunner runner)
{
    public const string ChangedMessage = "The operation changed in another program, so nothing was done. Check its state, then try again.";

    public async Task<OperationIdentity> ReadAsync(
        string repoPath,
        string gitDir,
        RepoState state,
        CancellationToken cancellationToken = default)
    {
        // HEAD is not in the list of a rebase: an amend or a commit in a terminal moves it within one step.
        string[] files = state switch
        {
            RepoState.Rebasing when Directory.Exists(Path.Combine(gitDir, "rebase-merge")) =>
                ["rebase-merge/head-name", "rebase-merge/orig-head", "rebase-merge/onto", "rebase-merge/msgnum"],
            RepoState.Rebasing => ["rebase-apply/head-name", "rebase-apply/orig-head", "rebase-apply/onto", "rebase-apply/next"],
            RepoState.ApplyingPatches => ["rebase-apply/next", "rebase-apply/last", "rebase-apply/abort-safety"],
            RepoState.Merging => ["MERGE_HEAD"],
            RepoState.CherryPicking => ["CHERRY_PICK_HEAD"],
            RepoState.Reverting => ["REVERT_HEAD"],
            // A squash merge with conflicts has only this file.
            RepoState.Clean when File.Exists(Path.Combine(gitDir, "SQUASH_MSG")) => ["SQUASH_MSG"],
            _ => [],
        };
        if (files.Length == 0)
        {
            return new OperationIdentity(state, string.Empty);
        }

        var parts = new List<string>();
        foreach (var file in files)
        {
            parts.Add(await ReadFileAsync(Path.Combine(gitDir, file), cancellationToken).ConfigureAwait(false));
        }

        if (state != RepoState.Rebasing)
        {
            var head = await runner.RunAsync(
                repoPath,
                ["rev-parse", "--verify", "--quiet", "HEAD"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            parts.Add(head.StandardOutput.Trim());
        }

        return new OperationIdentity(state, string.Join('\n', parts));
    }

    /// <param name="shown">The operation that the user saw when they chose the action.</param>
    public async Task ThrowIfChangedAsync(
        string repoPath,
        string gitDir,
        OperationIdentity shown,
        CancellationToken cancellationToken = default)
    {
        var state = await new StatusParser(runner).ReadStateAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);
        if (await ReadAsync(repoPath, gitDir, state, cancellationToken).ConfigureAwait(false) != shown)
        {
            throw new InvalidOperationException(ChangedMessage);
        }
    }

    // Git can remove the file at the same moment.
    private static async Task<string> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return (await StateFile.ReadAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
