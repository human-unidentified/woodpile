using System.Globalization;
using System.Runtime.CompilerServices;
using Woodpile.Core.Git;
using Woodpile.Core.Model;

namespace Woodpile.Core.Parsing;

public sealed class LogParser
{
    private const char FieldSeparator = '\x1f';
    private const string FormatArgument = "--format=%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s";

    private readonly GitRunner _runner;

    public LogParser(GitRunner runner)
    {
        _runner = runner;
    }

    public async IAsyncEnumerable<Commit> ReadHistoryAsync(
        string repoPath,
        HistoryScope scope,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "log" };
        if (scope.All)
        {
            arguments.Add("--all");
        }
        else
        {
            arguments.AddRange(scope.Revisions);
        }

        arguments.Add("--date-order");
        arguments.Add("-z");
        arguments.Add(FormatArgument);

        var options = new GitOptions { BackgroundRead = true };
        await foreach (var record in _runner.StreamAsync(repoPath, arguments, '\0', options, cancellationToken).ConfigureAwait(false))
        {
            if (record.Length == 0)
            {
                continue;
            }

            yield return ParseCommit(record);
        }
    }

    public async Task<string> ReadBodyAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show", "-s", "--format=%B", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);

        return result.StandardOutput.TrimEnd('\r', '\n');
    }

    public static Commit ParseCommit(string record)
    {
        var separators = new int[5];
        var searchStart = 0;
        for (var i = 0; i < separators.Length; i++)
        {
            var index = record.IndexOf(FieldSeparator, searchStart);
            if (index < 0)
            {
                throw new FormatException($"Invalid log record: expected at least {separators.Length + 1} fields.");
            }

            separators[i] = index;
            searchStart = index + 1;
        }

        var sha = record[..separators[0]];
        var parentsField = record[(separators[0] + 1)..separators[1]];
        var authorName = record[(separators[1] + 1)..separators[2]];
        var authorEmail = record[(separators[2] + 1)..separators[3]];
        var dateField = record[(separators[3] + 1)..separators[4]];
        var subject = record[(separators[4] + 1)..];

        if (!long.TryParse(dateField, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds))
        {
            throw new FormatException($"Invalid author date in log record: '{dateField}'.");
        }

        var parents = parentsField.Length == 0
            ? []
            : parentsField.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return new Commit(
            sha,
            parents,
            authorName,
            authorEmail,
            DateTimeOffset.FromUnixTimeSeconds(unixSeconds),
            subject);
    }
}
