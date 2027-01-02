using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Push from the toolbar and the menus, and the push after a commit.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class PushFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    /// <summary>Reads the status first, so the dialog names the branch that is checked out now.</summary>
    public async Task RunForCurrentBranchAsync(RepoTabViewModel tab)
    {
        await tab.RefreshStatusAsync();
        await RunAsync(tab, tab.BranchName);
    }

    /// <param name="selectedRemote">The remote that the user chose in a menu.</param>
    public async Task RunAsync(RepoTabViewModel tab, string localBranch, string? selectedRemote = null)
    {
        var remotes = await tab.GetRemotesAsync();
        if (remotes.Count == 0)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Push", "No remote repository configured.");
            return;
        }

        var resolvedRemote = string.IsNullOrWhiteSpace(selectedRemote)
            ? await tab.ResolveRemoteAsync(main.PushRemote)
            : null;
        var defaults = PushDefaults.Resolve(
            remotes.Select(remote => remote.Name).ToList(),
            selectedRemote,
            resolvedRemote,
            localBranch,
            tab.BranchName,
            tab.Upstream);
        main.BeginDialog(tab);
        var result = await dialogs.ShowPushAsync(new PushDialogRequest(
            remotes,
            localBranch,
            defaults.RemoteBranch,
            defaults.Remote,
            main.PushTrack,
            main.PushAllTags,
            Ahead: localBranch == tab.BranchName && tab.HasAhead ? tab.Ahead : null,
            ForcePush: await main.PushedRebases.NeedsForcePushAsync(tab, localBranch)));
        if (result is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(result.Remote))
        {
            await dialogs.ShowErrorAsync("Push", "Choose a remote repository.");
            return;
        }

        if (result.ForcePush && !await ConfirmForcePushAsync(result))
        {
            return;
        }

        main.PushRemote = result.Remote;
        main.PushTrack = result.Track;
        main.PushAllTags = result.PushAllTags;
        main.PersistPreferences();
        await PushAsync(tab, new PushOptions(
            result.Remote,
            result.LocalBranch,
            result.RemoteBranch,
            result.Track,
            result.PushAllTags,
            result.ForcePush));
    }

    /// <summary>Pushes the current branch to its upstream with no dialog.</summary>
    public async Task RunAfterCommitAsync(RepoTabViewModel tab)
    {
        if (tab.IsUpstreamDeleted)
        {
            await dialogs.ShowErrorAsync("Push", $"The commit is done, but it was not pushed. {tab.PushAfterCommitTip}");
            return;
        }

        if (await tab.SplitRemoteBranchAsync(tab.Upstream) is not var (remote, remoteBranch))
        {
            return;
        }

        await PushAsync(tab, new PushOptions(
            remote,
            tab.BranchName,
            remoteBranch,
            main.PushTrack,
            main.PushAllTags));
    }

    private Task<bool> ConfirmForcePushAsync(PushDialogResult result) =>
        dialogs.ConfirmAsync(new ConfirmRequest(
            "Force push",
            $"Force push '{result.LocalBranch}' to '{result.Remote}'?",
            "Commits on the remote that you do not have locally are lost.",
            "Force push",
            Dangerous: true));

    private Task PushAsync(RepoTabViewModel tab, PushOptions options) =>
        operations.RunAsync(tab, ProgressTitle.Push, (output, token) => tab.PushAsync(options, output, token), kind: ProgressKind.Network);
}
