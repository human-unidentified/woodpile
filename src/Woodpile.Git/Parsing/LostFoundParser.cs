using System.Globalization;
using System.Text.RegularExpressions;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Git.Parsing;

internal static partial class LostFoundParser
{
    public const string ReflogFormat = "--format=%H%x1f%gd%x1f%gs";
    public const string CommitFormat = "--format=%H%x1f%P%x1f%ct%x1f%s";

    private const string DanglingCommit = "dangling commit ";
    private const string Head = "HEAD";

    internal sealed record ReflogEntry(string Ref, string Time, string Action);

    internal sealed record CommitRecord(string Sha, IReadOnlyList<string> Parents, long Seconds, string Subject);

    public static IReadOnlyList<string> ParseFsck(string output) =>
        output.Split('\n')
            .Where(line => line.StartsWith(DanglingCommit, StringComparison.Ordinal))
            .Select(line => line[DanglingCommit.Length..].TrimEnd())
            .Where(IsSha)
            .ToList();

    /// <summary>The newest entry of each commit. An entry of a branch wins over the HEAD entry of the same time.</summary>
    /// <param name="output">Entries with unix dates, newest first.</param>
    public static IReadOnlyDictionary<string, ReflogEntry> ParseReflog(string output)
    {
        var entries = new Dictionary<string, ReflogEntry>(StringComparer.Ordinal);
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\x1f', 3);
            if (fields.Length < 3 || !IsSha(fields[0]))
            {
                continue;
            }

            var at = fields[1].LastIndexOf("@{", StringComparison.Ordinal);
            if (at <= 0)
            {
                continue;
            }

            var entry = new ReflogEntry(fields[1][..at], fields[1][(at + 2)..].TrimEnd('}'), fields[2].Trim());
            if (!entries.TryGetValue(fields[0], out var known)
                || (known.Ref == Head && entry.Ref != Head && known.Time == entry.Time))
            {
                entries[fields[0]] = entry;
            }
        }

        return entries;
    }

    public static IReadOnlyList<CommitRecord> ParseCommits(string output)
    {
        var commits = new List<CommitRecord>();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\x1f', 4);
            if (fields.Length == 4
                && IsSha(fields[0])
                && long.TryParse(fields[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds))
            {
                commits.Add(new CommitRecord(
                    fields[0],
                    fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    seconds,
                    fields[3].TrimEnd('\r', '\n')));
            }
        }

        return commits;
    }

    /// <summary>Keeps only the tips: a restored tip brings its parents back.</summary>
    public static LostFoundList Build(
        IReadOnlyList<CommitRecord> unreachable,
        IReadOnlyDictionary<string, ReflogEntry> reflog,
        int limit,
        bool isIncomplete)
    {
        // Woodpile deletes old snapshots all the time, so they would hide the commits of the user.
        var commits = unreachable.Where(commit => !SnapshotMessage.IsSnapshotSubject(commit.Subject)).ToList();
        var bySha = commits.ToDictionary(commit => commit.Sha, StringComparer.Ordinal);
        var stashes = commits.Where(commit => IsStash(commit, bySha)).Select(commit => commit.Sha).ToHashSet(StringComparer.Ordinal);
        var stashIndexes = stashes.Select(sha => bySha[sha].Parents[1]).ToHashSet(StringComparer.Ordinal);
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var commit in commits.Where(commit => !stashIndexes.Contains(commit.Sha)))
        {
            // A stash entry is not in History, so the commit below the stash has its own row.
            covered.UnionWith(stashes.Contains(commit.Sha) ? commit.Parents.Skip(1) : commit.Parents);
        }

        var tips = commits
            .Where(commit => !covered.Contains(commit.Sha))
            .OrderByDescending(commit => commit.Seconds)
            .Select(commit => new LostCommit(
                commit.Sha,
                ToTime(commit.Seconds),
                commit.Subject,
                commit.Parents.Count,
                stashes.Contains(commit.Sha),
                reflog.TryGetValue(commit.Sha, out var entry) ? $"{entry.Ref}: {entry.Action}" : null))
            .ToLookup(commit => commit.IsStash);
        return new LostFoundList(
            tips[false].Take(limit).ToList(),
            tips[false].Count(),
            tips[true].Take(limit).ToList(),
            tips[true].Count(),
            isIncomplete);
    }

    private static bool IsStash(CommitRecord commit, Dictionary<string, CommitRecord> bySha) =>
        commit.Parents.Count is 2 or 3
        && StashSubject().IsMatch(commit.Subject)
        && bySha.TryGetValue(commit.Parents[1], out var index)
        && index.Parents.Count == 1
        && index.Parents[0] == commit.Parents[0];

    private static DateTimeOffset ToTime(long seconds) =>
        DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(
            seconds,
            DateTimeOffset.MinValue.ToUnixTimeSeconds(),
            DateTimeOffset.MaxValue.ToUnixTimeSeconds()));

    private static bool IsSha(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigit);

    [GeneratedRegex("^(WIP on|On) .+: ", RegexOptions.CultureInvariant)]
    private static partial Regex StashSubject();
}
