using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Pull from the toolbar and the menus.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class PullFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    /// <param name="selectedRemoteBranch">The remote branch that the user chose in a menu, with the remote name.</param>
    public async Task RunAsync(RepoTabViewModel tab, string? selectedRemoteBranch = null)
    {
        var remotes = await tab.GetRemotesAsync();
        if (remotes.Count == 0)
        {
            await ShowErrorAsync(tab, "No remote repository configured.");
            return;
        }

        await tab.RefreshStatusAsync();
        var selected = selectedRemoteBranch is null
            ? null
            : RemoteBranchName.Split(remotes.Select(remote => remote.Name), selectedRemoteBranch);
        if (selectedRemoteBranch is not null && selected is null)
        {
            await ShowErrorAsync(tab, "The selected branch has no configured remote.");
            return;
        }

        var defaultRemote = selected?.Remote
            ?? await tab.ResolveRemoteAsync(main.PullRemote)
            ?? remotes[0].Name;
        var selectedBranch = selected?.Branch;
        var branches = await ReadBranchesAsync(defaultRemote);

        var request = new PullDialogRequest(
            remotes,
            branches,
            tab.BranchName,
            tab.Upstream,
            defaultRemote,
            selectedBranch,
            main.PullCommitMerged,
            main.PullIncludeMessages,
            main.PullNoFastForward,
            PullMode.For(PullBehaviorText.Parse(main.GetRepositorySettings(tab.RepoPath).PullBehavior), main.PullRebase),
            ReadBranchesAsync,
            remote => tab.ListRemoteHeadsAsync(remote),
            Behind: selectedRemoteBranch is null && tab.HasBehind ? tab.Behind : null);
        main.BeginDialog(tab);
        var result = await dialogs.ShowPullAsync(request);
        if (result is null)
        {
            return;
        }

        main.PullRemote = result.Remote;
        main.PullCommitMerged = result.CommitMerged;
        main.PullIncludeMessages = result.IncludeMessages;
        main.PullNoFastForward = result.NoFastForward;
        main.PullRebase = result.Rebase;
        main.PersistPreferences();
        var options = new PullOptions(
            result.Remote,
            result.RemoteBranch,
            result.CommitMerged,
            result.IncludeMessages,
            result.NoFastForward,
            result.Rebase,
            result.FastForwardOnly);
        var detail = $"{result.Remote}/{result.RemoteBranch} into {tab.BranchName}";
        await PullAsync(tab, ProgressTitle.Pull, options, detail);

        async Task<IReadOnlyList<string>> ReadBranchesAsync(string remote)
        {
            var names = (await tab.GetCachedRemoteBranchNamesAsync(remote)).ToList();
            if (selectedBranch is not null && remote == defaultRemote && !names.Contains(selectedBranch, StringComparer.Ordinal))
            {
                names.Add(selectedBranch);
            }

            return names;
        }
    }

    /// <summary>Pulls the current branch from its upstream with no dialog.</summary>
    public Task RunUpstreamAsync(RepoTabViewModel tab)
    {
        // A pull without the dialog does not show its mode, so a last choice from another repository must not start a rebase.
        var strategy = PullMode.For(PullBehaviorText.Parse(main.GetRepositorySettings(tab.RepoPath).PullBehavior), lastWasRebase: false);
        return PullAsync(tab, ProgressTitle.For("Pull"), new PullOptions(
            Rebase: strategy == PullStrategy.Rebase,
            FastForwardOnly: strategy == PullStrategy.FastForwardOnly));
    }

    private Task ShowErrorAsync(RepoTabViewModel tab, string message)
    {
        main.BeginDialog(tab);
        return dialogs.ShowErrorAsync("Pull", message);
    }

    private Task PullAsync(RepoTabViewModel tab, ProgressTitle title, PullOptions options, string? detail = null) =>
        operations.RunAsync(
            tab,
            title,
            (output, token) => tab.PullAsync(options, output, token),
            detail,
            kind: options.Rebase ? ProgressKind.Rewrite : ProgressKind.Local);
}
