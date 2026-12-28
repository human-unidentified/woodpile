using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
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

    private async void OnCreateHeadTagClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Tags.CreateAsync(tab, useSelectedCommit: false);
            }
        }, "New tag");
    }

    private async void OnTagContextRequested(object? sender, ContextRequestedEventArgs e)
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

    private async Task ShowTagContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var tagName = item.Name;
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        flyout.Items.Add(new MenuItem
        {
            Header = new TextBlock
            {
                Text = tagName,
                FontFamily = UiTokens.MonoFontFamily,
            },
            IsEnabled = false,
        });
        flyout.Items.Add(new Separator());
        AddAction("Checkout (detached HEAD)", () => viewModel.Tags.CheckoutDetachedAsync(tab, tagName, item.Sha));
        AddAction(
            "New branch from tag...",
            () => viewModel.Branches.CreateAsync(tab, item.Sha, $"From tag: {tagName}"));
        AddAction(
            remote is null ? "Push tag" : $"Push to {remote}",
            async () =>
            {
                if (remote is null)
                {
                    return;
                }

                await viewModel.Tags.PushAsync(tab, tagName, remote);
            },
            isEnabled: remote is not null);
        AddAction("Copy name", () => CopyTextAsync(tagName));
        AddAction("Delete...", () => viewModel.Tags.DeleteAsync(tab, tagName, remote));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async void OnRemoteBranchContextRequested(object? sender, ContextRequestedEventArgs e)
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

    private async Task ShowRemoteBranchContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var remoteBranchName = item.Name;
        var currentBranch = tab.BranchName == "detached HEAD" ? "HEAD" : tab.BranchName;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true, IBrush? foreground = null)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (foreground is not null)
            {
                menuItem.Foreground = foreground;
            }

            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        AddAction("Checkout as local branch...", () => ((MainWindowViewModel)DataContext!).Branches.CheckoutRemoteAsync(tab, remoteBranchName));
        if (DataContext is MainWindowViewModel viewModel)
        {
            AddAction(
                "Pull into current...",
                () => viewModel.Pull.RunAsync(tab, remoteBranchName),
                isEnabled: tab.BranchName != "detached HEAD");
            AddAction(
                $"Merge into {currentBranch}...",
                () => viewModel.Merge.ConfirmAndMergeAsync(tab, remoteBranchName));
        }
        AddAction(
            $"Rebase {currentBranch} onto this branch...",
            () => ConfirmAndRebaseBranchAsync(tab, remoteBranchName, $"refs/remotes/{remoteBranchName}"),
            isEnabled: tab.BranchName != "detached HEAD");
        var onBranch = tab.BranchName != "detached HEAD";
        var resetRev = string.IsNullOrEmpty(item.Sha) ? $"refs/remotes/{remoteBranchName}" : item.Sha;
        var resetItem = new MenuItem { Header = $"Reset {currentBranch} to this", IsEnabled = onBranch };
        void AddResetAction(string header, ResetMode mode, string detail)
        {
            var resetAction = new MenuItem { Header = header };
            resetAction.Click += async (_, _) => await RunUiAsync(
                () => ConfirmAndResetAsync(tab, resetRev, remoteBranchName, remoteBranchName, mode, detail),
                header);
            resetItem.Items.Add(resetAction);
        }

        AddResetAction("Soft", ResetMode.Soft, "Changes stay staged.");
        AddResetAction("Mixed", ResetMode.Mixed, "Changes stay in the working tree.");
        AddResetAction("Hard...", ResetMode.Hard, "Changes are discarded.");
        flyout.Items.Add(resetItem);
        var prIsBaseBranch = false;
        var prBranchName = tab.SplitKnownRemoteBranch(remoteBranchName)?.Branch ?? string.Empty;
        if (DataContext is MainWindowViewModel baseViewModel)
        {
            prIsBaseBranch = PullRequestBranchRule.IsBaseBranch(
                prBranchName,
                ResolveBaseBranchName(baseViewModel, tab));
        }

        AddAction(
            "Create pull request...",
            async () =>
            {
                if (DataContext is MainWindowViewModel prViewModel
                    && await SplitRemoteBranchOrShowErrorAsync(tab, remoteBranchName, "Create pull request") is var (prRemote, prBranch))
                {
                    await CreatePullRequestAsync(prViewModel, tab, prRemote, prBranch);
                }
            },
            isEnabled: !prIsBaseBranch);
        if (prIsBaseBranch && flyout.Items[^1] is MenuItem prItem)
        {
            ToolTip.SetShowOnDisabled(prItem, true);
            ToolTip.SetTip(prItem, PullRequestBranchRule.BaseBranchHint(prBranchName));
        }

        AddAction(
            $"Compare with {currentBranch}",
            () => ((MainWindowViewModel)DataContext!).Worktree.ShowBranchDiffAsync(
                tab,
                currentBranch,
                remoteBranchName,
                "Compare branches",
                "Compare branches"));
        AddAction("Copy name", () => CopyTextAsync(remoteBranchName));
        AddAction(
            "Delete remote branch...",
            () => DeleteRemoteBranchWithConfirmationAsync(tab, remoteBranchName),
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
            "Rebase",
            (output, token) => tab.RebaseBranchAsync(targetRef, output, token),
            kind: ProgressKind.Rewrite);
    }

    private async void OnRemoteBranchDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || !IsWithin(control, RemoteBranchesList)
                || string.IsNullOrEmpty(item.Name)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            e.Handled = true;
            await ((MainWindowViewModel)DataContext!).Branches.CheckoutRemoteAsync(tab, item.Name);
        }, "Checkout remote branch");
    }

    private async Task DeleteRemoteBranchWithConfirmationAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        if (await SplitRemoteBranchOrShowErrorAsync(tab, remoteBranchName, "Delete remote branch") is not var (remote, shortName))
        {
            return;
        }

        var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
            "Delete remote branch",
            $"Delete remote branch \"{remoteBranchName}\" from remote \"{remote}\"?",
            null,
            "Delete remote branch",
            dangerous: true));
        if (!confirm)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Delete remote branch",
            (output, token) => tab.DeleteRemoteBranchAsync(remote, shortName, output, token),
            kind: ProgressKind.Network);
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

    private async void OnStashClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Stashes.CreateAsync(tab);
            }
        }, "Stash");
    }

    private async void OnStashEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StashItem entry }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            await RunDialogCommandAsync(() => viewModel.Stashes.ShowDiffAsync(tab, entry), "Stash");
        }
    }

    private void OnStashContextRequested(object? sender, ContextRequestedEventArgs e)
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

    private void ShowStashContextMenu(
        Button button,
        StashItem entry,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        AddAction("Show changes", () => viewModel.Stashes.ShowDiffAsync(tab, entry));
        AddAction("Apply", () => viewModel.Stashes.ApplyAsync(tab, entry));
        AddAction("Pop", () => viewModel.Stashes.PopAsync(tab, entry));
        AddAction("Drop...", () => viewModel.Stashes.DropAsync(tab, entry));
        flyout.ShowAt(button, showAtPointer: showAtPointer);
    }
}
