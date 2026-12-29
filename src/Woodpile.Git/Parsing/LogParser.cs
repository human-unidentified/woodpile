using System.Globalization;
using System.Runtime.CompilerServices;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class LogParser
{
    private const char FieldSeparator = '\x1f';
    private const string FormatArgument = "--format=%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s";
    private static readonly string[] AllRefsArguments = ["--ignore-missing", "--branches", "--remotes", "--tags", "HEAD"];

    private readonly GitRunner _runner;

    public LogParser(GitRunner runner)
    {
        _runner = runner;
    }

    internal async Task<bool> IsObjectMissingAsync(
        string repoPath,
        string oid,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath, ["cat-file", "--batch-check"],
            new GitOptions { BackgroundRead = true, StandardInput = $"{oid}\n" },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardError.Length == 0 && result.StandardOutput.TrimEnd('\r', '\n') == $"{oid} missing";
    }

    public async IAsyncEnumerable<Commit> ReadHistoryAsync(
        string repoPath,
        HistoryScope scope,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "log", "--no-show-signature", "--encoding=UTF-8" };
        if (scope.All)
        {
            arguments.AddRange(AllRefsArguments);
        }

        arguments.AddRange(scope.Revisions);

        // Keep children before parents even when a ref points directly at an older ancestor.
        arguments.Add("--date-order");

        arguments.Add("-z");
        arguments.Add(FormatArgument);
        // End the revision list: a name that also exists as a folder must not be ambiguous.
        arguments.Add("--");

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

    public IAsyncEnumerable<FileHistoryCommit> ReadFileHistoryAsync(
        string repoPath,
        string path,
        CancellationToken cancellationToken = default) =>
        ReadPathHistoryAsync(repoPath, new PathHistoryQuery("HEAD", path, IsFolder: false, Follow: true), cancellationToken);

    public async IAsyncEnumerable<FileHistoryCommit> ReadPathHistoryAsync(
        string repoPath,
        PathHistoryQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var path = query.Path;
        var trackRenames = query.Follow && !query.IsFolder;
        var arguments = new List<string> { "log", "--no-show-signature", "--encoding=UTF-8" };
        if (trackRenames)
        {
            arguments.Add("--follow");
            arguments.Add("--name-status");
        }

        if (query.FirstParent)
        {
            arguments.Add("--first-parent");
        }

        arguments.Add("-z");
        arguments.Add(FormatArgument);
        arguments.Add("--end-of-options");
        arguments.Add(query.Revision);
        arguments.Add("--");
        if (path.Length > 0)
        {
            arguments.Add(path);
        }

        var options = new GitOptions { BackgroundRead = true };
        await using var enumerator = _runner
            .StreamAsync(repoPath, arguments, '\0', options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        Commit? commit = null;
        string? commitPath = null;
        string? commitOldPath = null;
        var fallbackPath = path;
        while (await enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            var token = enumerator.Current;
            if (token.Length == 0)
            {
                continue;
            }

            if (token.Contains(FieldSeparator))
            {
                if (commit is not null)
                {
                    var resolvedPath = commitPath ?? fallbackPath;
                    yield return new FileHistoryCommit(commit, resolvedPath, commitOldPath);
                    fallbackPath = resolvedPath;
                }

                commit = ParseCommit(token);
                commitPath = null;
                commitOldPath = null;
                continue;
            }

            var status = token.TrimStart('\r', '\n');
            if (status.Length == 0)
            {
                continue;
            }

            if (status[0] is 'R' or 'C')
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }

                var oldPath = enumerator.Current;
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }

                commitOldPath = oldPath;
                commitPath = enumerator.Current;
            }
            else
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }

                commitOldPath = null;
                commitPath = enumerator.Current;
            }
        }

        if (commit is not null)
        {
            yield return new FileHistoryCommit(commit, commitPath ?? fallbackPath, commitOldPath);
        }
    }

    public async Task<string> ReadBodyAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "-s", "--format=%B", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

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

        var clampedSeconds = Math.Clamp(
            unixSeconds,
            DateTimeOffset.MinValue.ToUnixTimeSeconds(),
            DateTimeOffset.MaxValue.ToUnixTimeSeconds());
        return new Commit(
            sha,
            parents,
            authorName,
            authorEmail,
            DateTimeOffset.FromUnixTimeSeconds(clampedSeconds),
            subject);
    }
}
