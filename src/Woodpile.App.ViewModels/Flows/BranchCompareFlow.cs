using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Opens the pinned comparison of two branches and goes to the commit that the user chooses.</summary>
// No ConfigureAwait(false) here: the dialog and the bound properties need the UI thread.
public sealed class BranchCompareFlow(MainWindowViewModel main, IDialogs dialogs, Action<string, Exception> logCritical)
{
    public static string CurrentBranchLabel(RepoTabViewModel tab) =>
        tab.BranchName is null or "" or "detached HEAD" ? "HEAD" : tab.BranchName;

    public Task CompareLocalBranchAsync(RepoTabViewModel tab, string branchName)
    {
        var currentLabel = CurrentBranchLabel(tab);
        var currentRef = currentLabel == "HEAD" ? "HEAD" : $"refs/heads/{currentLabel}";
        return CompareAsync(tab, currentLabel, currentRef, branchName, $"refs/heads/{branchName}");
    }

    public Task CompareRemoteBranchAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        var currentLabel = CurrentBranchLabel(tab);
        var currentRef = currentLabel == "HEAD" ? "HEAD" : $"refs/heads/{currentLabel}";
        return CompareAsync(tab, currentLabel, currentRef, remoteBranchName, $"refs/remotes/{remoteBranchName}");
    }

    public async Task CompareAsync(
        RepoTabViewModel tab,
        string currentLabel,
        string currentReference,
        string selectedLabel,
        string selectedReference)
    {
        if (!IsTabAvailable(tab))
        {
            return;
        }

        var ops = new BranchCompareOps(tab.Session.Runner);
        string currentSha;
        string selectedSha;
        try
        {
            currentSha = await ops.ResolveCommitAsync(tab.RepoPath, currentReference);
            selectedSha = await ops.ResolveCommitAsync(tab.RepoPath, selectedReference);
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or ArgumentException)
        {
            logCritical("Compare branches: resolve revisions", exception);
            if (!IsTabAvailable(tab))
            {
                return;
            }

            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync(
                "Compare branches",
                UiErrors.Message("Could not open the branch comparison. Try again."));
            return;
        }

        if (!IsTabAvailable(tab))
        {
            return;
        }

        var viewModel = main.CreateBranchCompareViewModel(
            tab,
            currentLabel,
            currentSha,
            selectedLabel,
            selectedSha);
        main.BeginDialog(tab);
        var chosen = await dialogs.ShowBranchCompareAsync(new BranchCompareDialogRequest(viewModel));
        if (string.IsNullOrEmpty(chosen) || !IsTabAvailable(tab))
        {
            return;
        }

        await tab.SelectCommitByShaAsync(chosen);
    }

    private bool IsTabAvailable(RepoTabViewModel tab) =>
        !tab.IsClosed && main.Tabs.Contains(tab) && ReferenceEquals(main.ActiveTab, tab);
}
