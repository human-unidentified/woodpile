using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnCreateTagClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Tags.CreateAsync(tab, useSelectedCommit: true);
            }
        }, "New tag");
    }

    internal async void OnCreateHeadTagClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Tags.CreateAsync(tab, useSelectedCommit: false);
            }
        }, "New tag");
    }

    internal async void OnTagContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || string.IsNullOrEmpty(item.Name))
            {
                return;
            }

            e.Handled = true;
            await ShowTagContextMenuAsync(control, item, viewModel, tab, showAtPointer: true);
        }, "Tag actions");
    }

    internal async Task ShowTagContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var tagName = item.Name;
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        menu.Item("Checkout (detached HEAD)…", () => viewModel.Tags.CheckoutDetachedAsync(tab, tagName, item.Sha));
        menu.Separator();
        menu.Item(
            remote is null ? "Push tag" : $"Push to {MenuBuilder.Literal(remote)}",
            () => remote is null ? Task.CompletedTask : viewModel.Tags.PushAsync(tab, tagName, remote),
            isEnabled: remote is not null,
            disabledTip: DisabledActionRules.NoRemoteReason);
        menu.Separator();
        menu.Item(
            "New branch from tag…",
            () => viewModel.Branches.CreateAsync(tab, item.Sha, $"From tag: {tagName}"));
        menu.Separator();
        menu.Item("Copy name", () => CopyTextAsync(tagName));
        menu.Item("Delete…", () => viewModel.Tags.DeleteAsync(tab, tagName, remote), foreground: LookupBrush("WpDangerBrush"));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    internal async void OnRemoteBranchContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || string.IsNullOrEmpty(item.Name))
            {
                return;
            }

            e.Handled = true;
            await ShowRemoteBranchContextMenuAsync(control, item, tab, showAtPointer: true);
        }, "Remote branch actions");
    }

    internal async Task ShowRemoteBranchContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var remoteBranchName = item.Name;
        var onBranch = !tab.Head.IsDetached;
        var currentBranch = MenuBuilder.Literal(tab.Head.Branch ?? "HEAD");
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        var viewModel = (MainWindowViewModel)DataContext!;
        var detachedReason = onBranch ? null : DisabledActionRules.DetachedHeadReason;

        menu.Item(
            "Checkout as local branch…",
            () => viewModel.Branches.CheckoutRemoteAsync(tab, remoteBranchName),
            isDefault: true);
        menu.Separator();

        menu.Item(
            "Pull into current…",
            () => viewModel.Pull.RunAsync(tab, remoteBranchName),
            isEnabled: onBranch,
            disabledTip: detachedReason);
        menu.Item(
            $"Merge into {currentBranch}…",
            () => viewModel.Merge.ConfirmAndMergeAsync(tab, remoteBranchName));
        menu.Item(
            $"Rebase {currentBranch} onto this branch…",
            () => ConfirmAndRebaseBranchAsync(tab, remoteBranchName, $"refs/remotes/{remoteBranchName}"),
            isEnabled: onBranch,
            disabledTip: detachedReason);
        menu.Item(
            "Compare with HEAD",
            () => viewModel.BranchCompare.CompareRemoteBranchAsync(tab, remoteBranchName));
        menu.Separator();

        var resetRev = string.IsNullOrEmpty(item.Sha) ? $"refs/remotes/{remoteBranchName}" : item.Sha;
        var reset = menu.Submenu($"Reset {currentBranch} to this", isEnabled: onBranch);
        SetDisabledHint(reset, detachedReason);
        void AddResetAction(string header, ResetMode mode, string detail, IBrush? foreground = null) =>
            menu.ChildItem(
                reset,
                header,
                () => ConfirmAndResetAsync(tab, resetRev, remoteBranchName, remoteBranchName, mode, detail),
                foreground: foreground);

        AddResetAction("Soft, keep staged…", ResetMode.Soft, "Changes stay staged.");
        AddResetAction("Mixed, keep in working tree…", ResetMode.Mixed, "Changes stay in the working tree.");
        menu.ChildSeparator(reset);
        AddResetAction("Hard, discard changes…", ResetMode.Hard, "Changes are discarded.", LookupBrush("WpDangerBrush"));

        var prBranchName = tab.SplitKnownRemoteBranch(remoteBranchName)?.Branch ?? string.Empty;
        var prIsBaseBranch = PullRequestBranchRule.IsBaseBranch(prBranchName, ResolveBaseBranchName(viewModel, tab));
        menu.Item(
            "Create pull request…",
            async () =>
            {
                if (await SplitRemoteBranchOrShowErrorAsync(tab, remoteBranchName, "Create pull request") is var (prRemote, prBranch))
                {
                    await CreatePullRequestAsync(viewModel, tab, prRemote, prBranch);
                }
            },
            isEnabled: !prIsBaseBranch,
            disabledTip: prIsBaseBranch ? PullRequestBranchRule.BaseBranchHint(prBranchName) : null);
        menu.Separator();

        menu.Item("Copy name", () => CopyTextAsync(remoteBranchName));
        menu.Item(
            "Delete remote branch…",
            () => viewModel.Branches.DeleteRemoteAsync(tab, item),
            foreground: LookupBrush("WpDangerBrush"));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task ConfirmAndRebaseBranchAsync(
        RepoTabViewModel tab,
        string targetBranch,
        string targetRef)
    {
        await tab.RefreshStatusAsync();
        var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
            "Rebase",
            $"Rebase {tab.BranchName} onto {targetBranch}?",
            "Local commits will be rewritten. Updating a published branch may require a force push.",
            "Rebase",
            dangerous: true));
        if (!confirm)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            ProgressTitle.For("Rebase"),
            (output, token) => tab.RebaseBranchAsync(targetRef, output, token),
            kind: ProgressKind.Rewrite);
    }

    internal async void OnRemoteBranchDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || !IsWithin(control, SidebarBorder.RemoteBranchesList)
                || string.IsNullOrEmpty(item.Name)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            e.Handled = true;
            await ((MainWindowViewModel)DataContext!).Branches.CheckoutRemoteAsync(tab, item.Name);
        }, "Checkout remote branch");
    }

    private async Task<(string Remote, string Branch)?> SplitRemoteBranchOrShowErrorAsync(RepoTabViewModel tab, string name, string title)
    {
        var parts = await tab.SplitRemoteBranchAsync(name);
        if (parts is null)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog(title, "The selected branch has no configured remote."));
        }

        return parts;
    }

    internal async void OnStashClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Stashes.CreateAsync(tab);
            }
        }, "Stash");
    }

    internal async void OnStashEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StashItem entry }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            await RunDialogCommandAsync(() => viewModel.Stashes.ShowDiffAsync(tab, entry), "Stash");
        }
    }

    internal void OnStashContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: StashItem entry } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        ShowStashContextMenu(button, entry, viewModel, tab, showAtPointer: true);
    }

    internal void ShowStashContextMenu(
        Button button,
        StashItem entry,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        menu.Item("Show changes", () => viewModel.Stashes.ShowDiffAsync(tab, entry));
        menu.Separator();
        menu.Item("Apply", () => viewModel.Stashes.ApplyAsync(tab, entry));
        menu.Item("Pop", () => viewModel.Stashes.PopAsync(tab, entry));
        menu.Separator();
        menu.Item("Drop…", () => viewModel.Stashes.DropAsync(tab, entry), foreground: LookupBrush("WpDangerBrush"));
        flyout.ShowAt(button, showAtPointer: showAtPointer);
    }
}
