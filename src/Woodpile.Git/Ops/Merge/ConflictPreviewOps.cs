using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>A trial merge that changes no ref, index or file.</summary>
public sealed class ConflictPreviewOps(GitRunner runner)
{
    /// <returns>Null when this git cannot make a trial merge.</returns>
    public async Task<ConflictPreview?> TryReadAsync(
        string repoPath,
        string ours,
        string theirs,
        CancellationToken cancellationToken = default)
    {
        if (!GitVersionRequirement.SupportsMergeTree(runner.Version))
        {
            return null;
        }

        string[] arguments = ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", "--", ours, theirs];
        var result = await runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return Parse(result.StandardOutput, result.ExitCode)
            ?? throw new GitException(runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }

    /// <returns>Null when the output is not the answer of a trial merge.</returns>
    internal static ConflictPreview? Parse(string output, int exitCode)
    {
        // The id of the merged tree and then the files with a conflict. Exit code 1 means there are some.
        var fields = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 0 || exitCode is not (0 or 1) || (exitCode == 1) != (fields.Length > 1))
        {
            return null;
        }

        return new ConflictPreview(fields[1..]);
    }
}
