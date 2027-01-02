using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public static class CommitSearch
{
    private const int BatchSize = 100;

    public static string Summary(int count, bool stopped = false) =>
        stopped ? $"Found {count}, search stopped" : $"Found {count}";

    /// <summary>
    /// Reads commit ids from git and passes the positions of the known commits on in batches.
    /// Returns false when git failed. The matches before the failure are passed on too.
    /// </summary>
    public static async Task<bool> ReadAsync(
        IAsyncEnumerable<string> lines,
        Func<string, int> findPosition,
        Func<IReadOnlyList<int>, Task> addMatches)
    {
        var completed = true;
        var batch = new List<int>();
        try
        {
            await foreach (var line in lines.ConfigureAwait(false))
            {
                var sha = line.Trim();
                var position = sha.Length == 40 ? findPosition(sha) : -1;
                if (position < 0)
                {
                    continue;
                }

                batch.Add(position);
                if (batch.Count == BatchSize)
                {
                    await addMatches(batch).ConfigureAwait(false);
                    batch = [];
                }
            }
        }
        catch (GitException)
        {
            completed = false;
        }

        if (batch.Count > 0)
        {
            await addMatches(batch).ConfigureAwait(false);
        }

        return completed;
    }
}
