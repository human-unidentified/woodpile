namespace Woodpile.App.ViewModels;

public static class ProgressStopText
{
    public const string StoppedMessage = "Stopped. Git finished the current command. The next steps did not run.";

    public const string WaitingHint = "Waiting for git to finish";

    private const string LocalDetail = "Woodpile does not interrupt git while it writes files. It waits until git finishes.";

    public static ProgressStopPrompt ForStop(ProgressKind kind, string operationTitle, bool hasStep)
    {
        const string title = "Stop operation";
        const string confirmLocal = "Stop after this step";
        if (kind == ProgressKind.Network)
        {
            return new ProgressStopPrompt(
                title,
                $"Stop {LowerFirst(operationTitle)}?",
                "Git stops the transfer. Local branches and files do not change.",
                "Stop");
        }

        if (hasStep)
        {
            return new ProgressStopPrompt(
                title,
                "Stop after the current step?",
                "Woodpile does not interrupt git while it writes files. The current step finishes. The next steps do not start.",
                confirmLocal);
        }

        var detail = kind == ProgressKind.Rewrite
            ? LocalDetail + " Then you can abort the rebase or undo it from the backup."
            : LocalDetail;
        return new ProgressStopPrompt(title, $"Stop {LowerFirst(operationTitle)}?", detail, confirmLocal);
    }

    private static string LowerFirst(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}
