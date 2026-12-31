using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Moves every local branch of the tab to its upstream.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class UpdateAllFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    private static ProgressTitle Title { get; } = new("Updating all branches", "Update all failed");

    public async Task RunAsync(RepoTabViewModel tab)
    {
        var updateAll = new UpdateAllOps(tab.Session.Runner);
        IReadOnlyList<BranchUpdateStep> plan = [];
        var error = await operations.RunAsync(
            tab,
            Title,
            (output, token) => tab.AutoFetchState.ClearAfterAsync(
                tab.ExecuteAndRefreshAsync(
                    async queuedToken =>
                    {
                        await updateAll.FetchAsync(tab.RepoPath, output, queuedToken);
                        plan = await updateAll.BuildPlanAsync(tab.RepoPath, queuedToken);
                    },
                    token),
                allRemotes: true,
                () => Task.FromResult(0)),
            "Fetching all remotes",
            closeOnSuccess: true,
            ProgressKind.Network);
        if (!string.IsNullOrEmpty(error) || tab.Progress.StopRequested)
        {
            return;
        }

        if (UpdateAllText.CreateQuestion(tab.RepoPath, plan) is { } question)
        {
            if (!ReferenceEquals(main.ActiveTab, tab))
            {
                main.StatusMessage = $"{Title.Cancelled} in {tab.Title}. It needs an answer. Run it again in that tab.";
                return;
            }

            main.BeginDialog(tab);
            if (!await dialogs.ConfirmAsync(question))
            {
                main.StatusMessage = Title.Cancelled;
                return;
            }
        }

        await operations.RunAsync(tab, Title, (output, token) => MoveAsync(tab, updateAll, plan, output, token), offerAbort: false);
    }

    private async Task<string?> MoveAsync(
        RepoTabViewModel tab,
        UpdateAllOps updateAll,
        IReadOnlyList<BranchUpdateStep> plan,
        Action<string> output,
        CancellationToken cancellationToken)
    {
        var results = new List<BranchUpdateResult>();
        try
        {
            var error = await tab.ExecuteAndRefreshAsync(
                token => updateAll.RunAsync(tab.RepoPath, plan, results.Add, token),
                cancellationToken);
            if (error is not null)
            {
                return error;
            }
        }
        finally
        {
            // Also after a stop, so the user sees which branches moved.
            output(UpdateAllText.Report(results));
        }

        var summary = UpdateAllText.Summary(results);
        tab.Progress.Detail = summary;
        tab.Progress.KeepOpen = results.Any(result => result.NeedsAttention);
        if (ReferenceEquals(main.ActiveTab, tab))
        {
            main.StatusMessage = $"Update all: {summary}";
        }

        return results.Any(result => result.Outcome == BranchUpdateOutcome.Failed)
            ? "Some branches were not updated. The report shows why."
            : null;
    }
}
