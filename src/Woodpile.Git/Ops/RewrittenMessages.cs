using System.Text;
using System.Text.Unicode;

namespace Woodpile.Git.Ops;

/// <summary>
/// What a rebase does to the messages that it writes again. Without i18n.commitEncoding, git converts
/// a message to UTF-8 and damages one that is not UTF-8 and names no encoding. With it, git keeps such
/// bytes, but converts every other message to that encoding.
/// </summary>
/// <param name="OwnEncoding">The normalized i18n.commitEncoding, or null when it is not set or is UTF-8.</param>
/// <param name="LegacyCommit">A commit whose message is not UTF-8 and cannot be converted.</param>
internal sealed record RewrittenMessages(string? BlockedReason, string? OwnEncoding, string? LegacyCommit)
{
    /// <summary>The arguments that go before "rebase".</summary>
    public string[] Override { get; init; } = [];

    /// <summary>The git log format that <see cref="Read"/> parses.</summary>
    public const string LogFormat = "--format=%H%x00%e%x00%B%x00";

    public static string? NormalizeEncoding(string name)
    {
        var normalized = name.Trim().Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
        return normalized is "" or "UTF8" ? null : normalized;
    }

    public static RewrittenMessages Read(byte[] log, string? ownEncoding)
    {
        string? utf8 = null;
        string? legacy = null;
        var tagged = new List<(string Encoding, string Commit)>();
        var rest = log.AsSpan();
        while (TryReadField(ref rest, out var sha) && TryReadField(ref rest, out var header) && TryReadField(ref rest, out var message))
        {
            if (Ascii.IsValid(message))
            {
                continue;
            }

            var commit = Encoding.ASCII.GetString(sha).Trim()[..7];
            var encoding = NormalizeEncoding(Encoding.ASCII.GetString(header));
            if (!Utf8.IsValid(message))
            {
                legacy ??= commit;
            }
            else if (encoding is null)
            {
                utf8 ??= commit;
            }
            else
            {
                tagged.Add((encoding, commit));
            }
        }

        return new RewrittenMessages(Judge(ownEncoding, utf8, legacy, tagged), ownEncoding, legacy);
    }

    private static string? Judge(string? own, string? utf8, string? legacy, List<(string Encoding, string Commit)> tagged)
    {
        if (own is null)
        {
            if (legacy is null)
            {
                return null;
            }

            return utf8 is not null || tagged.Select(item => item.Encoding).Distinct().Count() > 1
                ? CommitMessageRules.MixedEncodings(legacy)
                : CommitMessageRules.SetEncodingFirst(legacy);
        }

        var harmed = utf8 ?? tagged.FirstOrDefault(item => item.Encoding != own).Commit;
        if (harmed is null)
        {
            return null;
        }

        return legacy is not null || tagged.Any(item => item.Encoding == own)
            ? CommitMessageRules.MixedEncodings(harmed)
            : CommitMessageRules.UnsetEncodingFirst(harmed);
    }

    private static bool TryReadField(ref Span<byte> rest, out ReadOnlySpan<byte> field)
    {
        var end = rest.IndexOf((byte)0);
        if (end < 0)
        {
            field = default;
            return false;
        }

        field = rest[..end];
        rest = rest[(end + 1)..];
        return true;
    }
}
