using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.ViewModels.Flows;

public sealed class CloseConfirmationFlow(IDialogs dialogs)
{
    public Task<ConfirmOptionResult> WindowAsync() => dialogs.ConfirmOptionAsync(new ConfirmOptionRequest(
        "Close Woodpile", "Close Woodpile and its open windows?", null, "Close", Dangerous: true,
        Option: new ConfirmOption(
            "Do not ask again",
            "Close without this question. You can turn it on again in Settings, General.",
            IsChecked: false)));

    public Task<ConfirmOptionResult> TabAsync(string title) => dialogs.ConfirmOptionAsync(new ConfirmOptionRequest(
        "Close tab", "Close this repository tab?", title, "Close tab", Dangerous: true,
        Option: new ConfirmOption(
            "Do not ask again",
            "Close without this question. You can turn it on again in Settings, General.",
            IsChecked: false)));

    public Task<bool> BrowseAsync() => dialogs.ConfirmAsync(new ConfirmRequest(
        "Close Browse files", "Close this Browse files window?", null, "Close", Dangerous: true));

    public Task<bool> OperationsAsync(IReadOnlyList<RepoTabViewModel> busy, bool wholeWindow)
    {
        List<(string Operation, string Tab, ProgressKind Kind)> running = busy
            .Where(tab => !tab.IsOnlyQueued)
            .Select(tab => tab.Progress.IsRunning
                ? (tab.Progress.Title, tab.Title, tab.Progress.Kind)
                : (string.Empty, tab.Title, ProgressKind.Local))
            .ToList();
        var waiting = busy.Where(tab => tab.Queued.Count > 0).Select(tab => tab.Title).ToList();
        var prompt = ProgressStopText.ForClose(running, wholeWindow, waiting);
        return dialogs.ConfirmAsync(new ConfirmRequest(
            prompt.Title, prompt.Question, prompt.Detail, prompt.ConfirmText, Dangerous: true));
    }

    public Task<bool> CancelPendingAsync() => dialogs.ConfirmAsync(new ConfirmRequest(
        "Close Woodpile",
        "Woodpile closes when git finishes.",
        "Cancel the close to keep working. The running commands still stop after their current step.",
        "Don't close",
        Dangerous: false));
}
