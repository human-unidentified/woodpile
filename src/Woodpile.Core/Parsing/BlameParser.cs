using System.Globalization;
using Woodpile.Core.Model;

namespace Woodpile.Core.Parsing;

/// <summary>
/// Parses the output of <c>git blame --incremental</c> and <c>--porcelain</c>. One instance parses one output.
/// Git writes the commit tags only the first time a commit appears, so the parser remembers commits.
/// </summary>
public sealed class BlameParser
{
    private readonly Dictionary<string, BlameCommit> _commits = new(StringComparer.Ordinal);
    private Header? _header;
    private Tags _tags;

    public static IReadOnlyList<BlameEntry> ParseIncremental(IEnumerable<string> lines)
    {
        var parser = new BlameParser();
        var entries = new List<BlameEntry>();
        foreach (var line in lines)
        {
            if (parser.FeedIncremental(line) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    public static BlamePorcelainResult ParsePorcelain(IEnumerable<string> lines)
    {
        var parser = new BlameParser();
        var entries = new List<BlameEntry>();
        var text = new List<string>();
        foreach (var line in lines)
        {
            parser.FeedPorcelain(line, entries, text);
        }

        return new BlamePorcelainResult(entries, text);
    }

    /// <summary>Feeds one output line. Returns an entry when the line closes one.</summary>
    public BlameEntry? FeedIncremental(string line)
    {
        line = TrimEndOfLine(line);
        if (_header is null)
        {
            _header = TryParseHeader(line);
            _tags = default;
            return null;
        }

        if (TryParseHeader(line) is { } next && next.HasCount)
        {
            // The previous record had no "filename" line: drop it and start the new one.
            _header = next;
            _tags = default;
            return null;
        }

        if (!TryReadTag(line, out var key, out var value))
        {
            return null;
        }

        if (key != "filename")
        {
            _tags.Apply(key, value);
            return null;
        }

        var header = _header.Value;
        _header = null;
        var commit = ResolveCommit(header.Sha, GitQuotedPath.Unquote(value));
        return new BlameEntry(commit, header.SourceLine, header.FinalLine, header.Count);
    }

    private void FeedPorcelain(string line, List<BlameEntry> entries, List<string> text)
    {
        if (line.StartsWith('\t'))
        {
            text.Add(line[1..]);
            if (_header is { HasCount: true } header)
            {
                var commit = _commits.TryGetValue(header.Sha, out var known)
                    ? known
                    : ResolveCommit(header.Sha, string.Empty);
                entries.Add(new BlameEntry(commit, header.SourceLine, header.FinalLine, header.Count));
                _header = header with { HasCount = false };
            }

            return;
        }

        line = TrimEndOfLine(line);
        if (TryParseHeader(line) is { } next)
        {
            _header = next;
            _tags = default;
            return;
        }

        if (_header is null || !TryReadTag(line, out var key, out var value))
        {
            return;
        }

        if (key == "filename")
        {
            ResolveCommit(_header.Value.Sha, GitQuotedPath.Unquote(value));
        }
        else
        {
            _tags.Apply(key, value);
        }
    }

    private BlameCommit ResolveCommit(string sha, string path)
    {
        if (_commits.TryGetValue(sha, out var known))
        {
            return known;
        }

        var commit = new BlameCommit(
            sha,
            _tags.AuthorName ?? string.Empty,
            _tags.AuthorMail ?? string.Empty,
            _tags.AuthorTime(),
            _tags.Summary ?? string.Empty,
            _tags.IsBoundary,
            _tags.PreviousSha,
            _tags.PreviousPath,
            path);
        _commits.Add(sha, commit);
        return commit;
    }

    private static string TrimEndOfLine(string line) => line.EndsWith('\r') ? line[..^1] : line;

    private static bool TryReadTag(string line, out string key, out string value)
    {
        var space = line.IndexOf(' ');
        if (space < 0)
        {
            key = line;
            value = string.Empty;
            return line.Length > 0;
        }

        key = line[..space];
        value = line[(space + 1)..];
        return true;
    }

    private static Header? TryParseHeader(string line)
    {
        var firstSpace = line.IndexOf(' ');
        if (firstSpace is not (40 or 64) || !IsHex(line.AsSpan(0, firstSpace)))
        {
            return null;
        }

        var parts = line.Split(' ');
        if (parts.Length is not (3 or 4)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var source)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var final))
        {
            return null;
        }

        var count = 1;
        if (parts.Length == 4
            && !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out count))
        {
            return null;
        }

        return new Header(parts[0], source, final, count, parts.Length == 4);
    }

    private static bool IsHex(ReadOnlySpan<char> value)
    {
        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct Header(string Sha, int SourceLine, int FinalLine, int Count, bool HasCount);

    private struct Tags
    {
        public string? AuthorName;
        public string? AuthorMail;
        public string? Summary;
        public string? PreviousSha;
        public string? PreviousPath;
        public bool IsBoundary;
        private long _authorTime;
        private TimeSpan _authorOffset;

        public void Apply(string key, string value)
        {
            switch (key)
            {
                case "author":
                    AuthorName = value;
                    break;
                case "author-mail":
                    AuthorMail = value.Trim('<', '>');
                    break;
                case "author-time":
                    long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _authorTime);
                    break;
                case "author-tz":
                    _authorOffset = ParseOffset(value);
                    break;
                case "summary":
                    Summary = value;
                    break;
                case "boundary":
                    IsBoundary = true;
                    break;
                case "previous":
                    var space = value.IndexOf(' ');
                    if (space > 0)
                    {
                        PreviousSha = value[..space];
                        PreviousPath = GitQuotedPath.Unquote(value[(space + 1)..]);
                    }

                    break;
            }

            // Other tags (committer, committer-*, ignored, unblamable, future ones) are skipped on purpose.
        }

        public readonly DateTimeOffset AuthorTime() =>
            DateTimeOffset.FromUnixTimeSeconds(_authorTime).ToOffset(_authorOffset);

        private static TimeSpan ParseOffset(string value)
        {
            if (value.Length != 5
                || value[0] is not ('+' or '-')
                || !int.TryParse(value.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
                || !int.TryParse(value.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            {
                return TimeSpan.Zero;
            }

            var offset = new TimeSpan(hours, minutes, 0);
            return value[0] == '-' ? -offset : offset;
        }
    }
}
