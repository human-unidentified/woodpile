using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The Commit button and its shortcut, with the check of the staged changes.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class CommitFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    private readonly HashSet<RepoTabViewModel> _committing = [];

    /// <returns>True when the commit is done and the user wants a push now.</returns>
    public async Task<bool> RunAsync(RepoTabViewModel tab)
    {
        // The dialog of the check can be open for this tab already.
        if (!tab.CanCommit || !_committing.Add(tab))
        {
            return false;
        }

        try
        {
            var pushAfter = main.PushAfterCommit && tab.CanPushAfterCommit;
            return await CommitCheckedAsync(tab) && pushAfter;
        }
        finally
        {
            _committing.Remove(tab);
        }
    }

    /// <returns>True after a commit with no request to stop.</returns>
    private async Task<bool> CommitCheckedAsync(RepoTabViewModel tab)
    {
        var guard = new CommitGuardOps(tab.Session.Runner);
        CommitGuardReport? accepted = null;
        while (true)
        {
            CommitGuardReport? found = null;
            var error = await operations.RunAsync(
                tab,
                ProgressTitle.Commit,
                (output, token) => tab.CommitAsync(output, MayCommitAsync, token));
            if (found is null)
            {
                return string.IsNullOrEmpty(error) && !tab.Progress.StopRequested;
            }

            if (tab.Progress.StopRequested || tab.Progress.IsClosing || operations.CloseAfterOperations)
            {
                return false;
            }

            tab.Progress.Dismiss();
            // No dialog opens over another tab, so say what happened.
            if (!ReferenceEquals(main.ActiveTab, tab))
            {
                main.StatusMessage = $"Nothing was committed in {tab.Title}: the check found items to review. Commit again.";
                return false;
            }

            main.BeginDialog(tab);
            var answer = await dialogs.ShowCommitGuardAsync(new CommitGuardDialogRequest(found));
            if (answer is null || tab.Progress.IsClosing || !main.Tabs.Contains(tab) || !tab.CanCommit)
            {
                return false;
            }

            if (answer.Allow is { } finding)
            {
                main.AllowGuardFingerprint(tab.RepoPath, finding.Fingerprint);
                accepted = null;
            }
            else
            {
                accepted = found;
            }

            async Task<bool> MayCommitAsync(CancellationToken token)
            {
                // "Commit anyway" is for what the dialog showed. Another program can stage more meanwhile.
                if (accepted is not null
                    && (accepted.Staged is null || accepted.Staged == await guard.ReadStagedAsync(tab.RepoPath, token)))
                {
                    return true;
                }

                tab.Progress.Detail = "Checking staged changes";
                var allowed = main.GetRepositorySettings(tab.RepoPath).AllowedGuardFingerprints.ToHashSet(StringComparer.Ordinal);
                var report = await Task.Run(() => guard.ScanAsync(tab.RepoPath, allowed, token), token);
                tab.Progress.Detail = string.Empty;
                if (report.HasNothingToShow)
                {
                    return true;
                }

                found = report;
                return false;
            }
        }
    }
}
