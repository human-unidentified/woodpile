using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

internal static class RemoteRefDelete
{
    /// <summary>Deletes the ref on the remote only while it still has the value that the user saw.</summary>
    public static async Task RunAsync(
        GitRunner runner,
        string repoPath,
        string remote,
        string refName,
        string expectedId,
        string changedMessage,
        string? failureNote,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        // An empty value in the lease means "the ref must not exist".
        if (string.IsNullOrWhiteSpace(expectedId))
        {
            throw new ArgumentException("The expected object id is required.", nameof(expectedId));
        }

        string[] arguments = ["push", "--porcelain", $"--force-with-lease={refName}:{expectedId}", "--end-of-options", remote, ":" + refName];
        var result = await runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { KillOnCancel = true, ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        // --porcelain writes the reason of a rejected ref to stdout, not to stderr.
        var rejected = result.StandardOutput.Split('\n').FirstOrDefault(line => line.StartsWith('!'))?.TrimEnd('\r');
        var error = rejected?.EndsWith("[rejected] (stale info)", StringComparison.Ordinal) == true
            ? changedMessage
            : string.Join(Environment.NewLine, new[] { (result.StandardError + rejected).Trim(), failureNote }.OfType<string>());
        throw new GitException(runner.ExecutablePath, arguments, repoPath, result.ExitCode, error);
    }
}
