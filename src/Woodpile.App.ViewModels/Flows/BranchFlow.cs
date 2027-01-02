using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Create and delete local and remote branches, and check out a remote branch as a local one.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class BranchFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    public async Task CreateAsync(
        RepoTabViewModel tab,
        string? startBranch = null,
        string? startLabel = null)
    {
        var selected = startBranch is null ? tab.CommitDetails.SelectedCommit : null;
        var existingBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var request = new BranchDialogRequest(
            selected?.ShortSha,
            selected?.Subject,
            startBranch,
            startLabel,
            existingBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token));
        main.BeginDialog(tab);
        var result = await dialogs.ShowBranchAsync(request);
        if (result is null || string.IsNullOrWhiteSpace(result.Name))
        {
            return;
        }

        var startPoint = result.UseSelectedCommit ? selected?.Sha : startBranch;
        await operations.RunAsync(tab, ProgressTitle.For("Create branch"), (_, token) =>
            main.CreateBranchAsync(tab, result.Name, result.Checkout, startPoint, token));
    }

    public async Task DeleteAsync(RepoTabViewModel tab, BranchItem branch)
    {
        if (DisabledActionRules.DeleteBranchBlockedReason(branch.IsCurrent, branch.Worktree) is not null)
        {
            return;
        }

        var merged = await new WorktreeOps(tab.Session.Runner).IsBranchMergedAsync(tab.RepoPath, branch.Name, "HEAD");
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            merged ? "Delete branch" : "Force delete branch",
            merged ? $"Delete branch \"{branch.Name}\"?" : $"Branch '{branch.Name}' is not fully merged. Delete it anyway?",
            null,
            merged ? "Delete branch" : "Force delete",
            Dangerous: true));
        if (!confirm)
        {
            return;
        }

        await operations.RunAsync(tab, ProgressTitle.For(merged ? "Delete" : "Force delete"), (output, token) =>
            tab.DeleteBranchAsync(branch.Name, !merged, output, token));
    }

    public async Task DeleteRemoteAsync(RepoTabViewModel tab, SidebarRefItem branch)
    {
        if (await tab.SplitRemoteBranchAsync(branch.Name) is not var (remote, shortName))
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Delete remote branch", "The selected branch has no configured remote.");
            return;
        }

        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Delete remote branch",
            $"Delete remote branch \"{branch.Name}\" from remote \"{remote}\"?",
            null,
            "Delete remote branch",
            Dangerous: true));
        if (!confirm)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Delete remote branch"),
            (output, token) => tab.DeleteRemoteBranchAsync(remote, shortName, branch.Sha, output, token),
            kind: ProgressKind.Network);
    }

    public async Task CheckoutRemoteAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        var localBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        // The remote can be removed from the config while its branches are still here.
        var localName = RemoteBranchName.LocalName(
            (await tab.GetRemotesAsync()).Select(remote => remote.Name),
            remoteBranchName);
        var request = new CheckoutRemoteDialogRequest(
            remoteBranchName,
            localName,
            localBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token),
            tab.WorktreeList.CaptureBranchWorktrees());
        main.BeginDialog(tab);
        var result = await dialogs.ShowCheckoutRemoteAsync(request);
        if (result is null || string.IsNullOrWhiteSpace(result.LocalBranchName))
        {
            return;
        }

        if (result.CheckoutExisting && tab.WorktreeList.WorktreeOf(result.LocalBranchName) is { } worktree)
        {
            await main.OpenBranchWorktreeAsync(worktree);
            return;
        }

        if (result.CheckoutExisting)
        {
            await operations.RunAsync(tab, ProgressTitle.For("Checkout remote branch"), (_, token) =>
                main.CheckoutBranchAsync(tab, result.LocalBranchName, token));
            return;
        }

        await operations.RunAsync(tab, ProgressTitle.For("Checkout remote branch"), (_, token) =>
            tab.CheckoutRemoteAsLocalAsync(
                result.LocalBranchName,
                remoteBranchName,
                result.Track,
                token));
    }
}
