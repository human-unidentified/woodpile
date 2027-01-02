using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class BlameTestHelpers
{
    public static string CommitAs(TempRepo repo, string author, string message)
    {
        repo.Run("add", "-A");
        repo.Run("-c", $"user.name={author}", "-c", $"user.email={author.ToLowerInvariant()}@example.invalid", "commit", "--quiet", "-m", message);
        return repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    public static async Task<List<BlameEntry>> StreamAsync(
        TempRepo repo,
        string? sha,
        string path,
        BlameOptions? options = null)
    {
        var entries = new List<BlameEntry>();
        await foreach (var entry in new BlameOps(repo.Runner).StreamAsync(repo.RepoPath, sha, path, options))
        {
            entries.Add(entry);
        }

        return entries;
    }

    public static string[] ShaPerLine(IEnumerable<BlameEntry> entries, int lineCount)
    {
        var result = new string[lineCount];
        foreach (var entry in entries)
        {
            for (var i = 0; i < entry.LineCount; i++)
            {
                result[entry.FinalLine - 1 + i] = entry.Commit.Sha;
            }
        }

        return result;
    }

    public sealed class RecordingLog : ICommandLog
    {
        public List<CommandLogEntry> Entries { get; } = [];

        public void Log(CommandLogEntry entry) => Entries.Add(entry);
    }
}
