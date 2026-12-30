namespace Woodpile.Git.Model;

internal static class RewriteActionText
{
    public static string? ToGitWord(RewriteAction action) => action switch
    {
        RewriteAction.Reword => "reword",
        RewriteAction.Fixup => "fixup",
        RewriteAction.Drop => "drop",
        _ => null,
    };

    public static bool TryParse(string text, out RewriteAction action)
    {
        switch (text)
        {
            case "reword":
                action = RewriteAction.Reword;
                return true;
            case "fixup":
                action = RewriteAction.Fixup;
                return true;
            case "drop":
                action = RewriteAction.Drop;
                return true;
            default:
                action = default;
                return false;
        }
    }
}
