namespace Woodpile.App.ViewModels.Flows;

/// <summary>The Commit button and its shortcut.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class CommitFlow(MainWindowViewModel main, OperationRunner operations, PushFlow push)
{
    public async Task RunAsync(RepoTabViewModel tab)
    {
        if (!tab.CanCommit)
        {
            return;
        }

        var pushAfter = main.PushAfterCommit && tab.CanPushAfterCommit;
        var error = await operations.RunAsync(tab, ProgressTitle.Commit, (output, token) => tab.CommitAsync(output, token));
        if (pushAfter && string.IsNullOrEmpty(error) && !tab.Progress.StopRequested)
        {
            await push.RunAfterCommitAsync(tab);
        }
    }
}
