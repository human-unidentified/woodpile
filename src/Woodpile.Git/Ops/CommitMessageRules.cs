using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

public static class CommitMessageRules
{
    public static bool IsUnchanged(StoredMessage stored, string text) => Normalize(stored.Text) == Normalize(text);

    /// <returns>Why <paramref name="text"/> must not be written, or null.</returns>
    public static string? BlockedReason(StoredMessage? stored, string text)
    {
        if (stored is not { IsDamaged: true })
        {
            return null;
        }

        var name = stored.Commit ?? "The prepared message";
        if (IsUnchanged(stored, text))
        {
            if (stored.GitKeepsBytes)
            {
                return null;
            }

            return stored.HasOwnEncoding
                ? $"{name} is not UTF-8. Write a new message."
                : $"{name} is not UTF-8. Set i18n.commitEncoding, or write a new message.";
        }

        return text.Contains('\uFFFD') ? $"Replace every \uFFFD. {name} is not UTF-8." : null;
    }

    public static string SetEncodingFirst(string commit) => $"{commit} is not UTF-8. Set i18n.commitEncoding first.";

    public static string UnsetEncodingFirst(string commit) => $"{commit} would be damaged. Unset i18n.commitEncoding first.";

    public static string MixedEncodings(string commit) =>
        $"This history has mixed encodings ({commit}). Git would damage a message.";

    public static string AsciiOnly(string commit) =>
        $"This history has mixed encodings ({commit}). Write the new message in ASCII.";

    public static string NoSafeEncoding(string commit) =>
        $"This history has mixed encodings ({commit}). Git would damage a message. Change i18n.commitEncoding, or finish this in a terminal.";

    public static string AuthorNotUtf8(string commit) =>
        $"The author name of {commit} is not UTF-8, and git would damage it. Abort the rebase.";

    public static string NameNeedsUtf8(string encoding) =>
        $"A branch or remote name would be damaged in {encoding} with a list of commits. Pull without the list, or change i18n.commitEncoding.";

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
}
