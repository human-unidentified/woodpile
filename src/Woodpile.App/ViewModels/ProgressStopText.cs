namespace Woodpile.App.ViewModels;

public static class ProgressStopText
{
    public const string StoppedMessage = "Stopped. Git finished the current command. The next steps did not run.";

    public const string StoppedAfterStep = "Stopped after the current step.";

    public const string WaitingHint = "Waiting for git to finish";

    public const string WaitingForClose = "Waiting for git to finish…";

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

    /// <param name="waiting">The tabs with a command that waits for another git command. A close drops these commands.</param>
    public static ProgressStopPrompt ForClose(
        IReadOnlyList<(string Operation, string Tab, ProgressKind Kind)> running,
        bool wholeWindow,
        IReadOnlyList<string> waiting)
    {
        if (waiting.Count == 0)
        {
            return ForClose(running, wholeWindow);
        }

        const string dropped = "Commands that still wait do not run.";
        if (running.Count > 0)
        {
            var prompt = ForClose(running, wholeWindow);
            return prompt with { Detail = $"{prompt.Detail} {dropped}" };
        }

        return new ProgressStopPrompt(
            wholeWindow ? "Close Woodpile" : "Close tab",
            $"Commands in {(waiting.Count == 1 ? waiting[0] : $"{waiting.Count} tabs")} wait until another git command ends.",
            $"If you close {(wholeWindow ? "Woodpile" : "the tab")}, they do not run.",
            wholeWindow ? "Close" : "Close tab");
    }

    public static ProgressStopPrompt ForClose(
        IReadOnlyList<(string Operation, string Tab, ProgressKind Kind)> running,
        bool wholeWindow)
    {
        var title = wholeWindow ? "Close Woodpile" : "Close tab";
        var target = wholeWindow ? "Woodpile" : "the tab";
        var suffix = wholeWindow ? string.Empty : " tab";
        if (running.Count == 1)
        {
            var (operation, tab, kind) = running[0];
            return kind == ProgressKind.Network
                ? new ProgressStopPrompt(
                    title,
                    $"{Describe(operation)} is running in {tab}. Stop it and close {target}?",
                    "Git stops the transfer. Local branches and files do not change.",
                    "Stop and close" + suffix)
                : new ProgressStopPrompt(
                    title,
                    $"{Describe(operation)} is changing files in {tab}.",
                    $"Woodpile will wait until git finishes, then close {target}.",
                    "Wait and close" + suffix);
        }

        var question = $"Git operations are running in {running.Count} tabs.";
        return running.All(item => item.Kind == ProgressKind.Network)
            ? new ProgressStopPrompt(title, question, "Woodpile stops them and closes.", "Stop and close" + suffix)
            : new ProgressStopPrompt(
                title,
                question,
                "Woodpile stops network transfers and waits until git finishes the other operations, then closes.",
                "Wait and close" + suffix);
    }

    private static string Describe(string operationTitle) => operationTitle switch
    {
        "Committing" => "A commit",
        "Pulling" => "A pull",
        "Pushing" => "A push",
        "Fetching" => "A fetch",
        _ => "An operation",
    };

    private static string LowerFirst(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}
