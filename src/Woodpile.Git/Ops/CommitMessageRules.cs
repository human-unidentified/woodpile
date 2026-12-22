using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

public static class CommitMessageRules
{
    public const string GitWouldChange =
        "Not UTF-8. Set i18n.commitEncoding, or write a new message.";

    public const string ReplaceCharacters =
        "Replace every \uFFFD. It stands for text that is not UTF-8.";

    public const string HistoryWouldChange =
        "A message in this history is not UTF-8. Set i18n.commitEncoding first.";

    public static bool IsUnchanged(StoredMessage stored, string text) => Normalize(stored.Text) == Normalize(text);

    /// <returns>Why <paramref name="text"/> must not be written, or null.</returns>
    public static string? BlockedReason(StoredMessage? stored, string text)
    {
        if (stored is not { IsDamaged: true })
        {
            return null;
        }

        if (IsUnchanged(stored, text))
        {
            return stored.GitKeepsBytes ? null : GitWouldChange;
        }

        return text.Contains('\uFFFD') ? ReplaceCharacters : null;
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
}
