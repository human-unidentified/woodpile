namespace Woodpile.App.ViewModels;

internal static class CommitMessageReplace
{
    public static bool NeedsConfirmation(string current, string candidate)
    {
        return !string.IsNullOrWhiteSpace(current) && Normalize(current) != Normalize(candidate);

        static string Normalize(string message) => message.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
    }
}
