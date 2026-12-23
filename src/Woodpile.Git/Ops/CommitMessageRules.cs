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

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
}
