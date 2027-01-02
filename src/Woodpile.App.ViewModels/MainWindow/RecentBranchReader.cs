using System.Collections.Concurrent;

namespace Woodpile.App.ViewModels;

/// <summary>Reads the current branch of a repository from its HEAD file, with no git.</summary>
internal static class RecentBranchReader
{
    private const int MaxReads = 4;
    private const string LinkPrefix = "gitdir:";
    private const string BranchPrefix = "ref: refs/heads/";

    /// <returns>The branch, "detached HEAD", or null when the files do not tell.</returns>
    public static string? Read(string repositoryPath)
    {
        try
        {
            var gitDir = Path.Combine(repositoryPath, ".git");
            if (File.Exists(gitDir))
            {
                var link = File.ReadAllText(gitDir).Trim();
                if (!link.StartsWith(LinkPrefix, StringComparison.Ordinal))
                {
                    return null;
                }

                gitDir = Path.Combine(repositoryPath, link[LinkPrefix.Length..].Trim());
            }

            var head = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
            if (head.StartsWith(BranchPrefix, StringComparison.Ordinal))
            {
                var branch = head[BranchPrefix.Length..];
                // The reftable format keeps this placeholder in HEAD.
                return branch is "" or ".invalid" ? null : branch;
            }

            return head.Length is 40 or 64 && head.All(char.IsAsciiHexDigit) ? "detached HEAD" : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads off the calling thread and reports each branch on the context of the caller. A cancel does not wait for a
    /// read that hangs on a network folder.
    /// </summary>
    public static Task ReadAllAsync(
        IEnumerable<string> paths,
        Func<string, string?> read,
        Action<string, string> found,
        CancellationToken cancellationToken)
    {
        var queue = new ConcurrentQueue<string>(paths);
        return Task.WhenAll(Enumerable.Range(0, MaxReads).Select(_ => ReadNextAsync()));

        async Task ReadNextAsync()
        {
            while (!cancellationToken.IsCancellationRequested && queue.TryDequeue(out var path))
            {
                if (await Task.Run(() => read(path), cancellationToken).WaitAsync(cancellationToken) is { } branch)
                {
                    found(path, branch);
                }
            }
        }
    }
}
