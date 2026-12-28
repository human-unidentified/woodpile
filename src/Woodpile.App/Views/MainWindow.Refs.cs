using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnCreateTagClick(object? sender, RoutedEventArgs e) =>
        await RunDialogCommandAsync(() => CreateTagAsync(useSelectedCommit: true), "New tag");

    private async void OnCreateHeadTagClick(object? sender, RoutedEventArgs e) =>
        await RunDialogCommandAsync(() => CreateTagAsync(useSelectedCommit: false), "New tag");

    private async Task CreateTagAsync(bool useSelectedCommit)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        if (useSelectedCommit && tab.SelectedCommit is { } selected)
        {
            await OpenCreateTagDialogAsync(viewModel, tab, selected.Sha, selected.ShortSha, selected.Subject);
            return;
        }

        try
        {
            var head = await tab.Session.ReadHeadAsync();
            if (string.IsNullOrEmpty(head.Sha))
            {
                await ShowTabDialogAsync(tab, new ErrorDialog("New tag", "Repository has no commits."));
                return;
            }

            var body = await tab.Session.ReadBodyAsync(head.Sha);
            var subject = body.Split('\n')[0].TrimEnd('\r');
            var shortSha = ShaText.ShortSha(head.Sha);
            await OpenCreateTagDialogAsync(viewModel, tab, head.Sha, shortSha, subject);
        }
        catch (GitException exception)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog("New tag", FormatError(exception)));
        }
    }

    private async Task OpenCreateTagDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string sha,
        string shortSha,
        string subject)
    {
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        var existingTags = await tab.GetTagNamesAsync();
        var tagOps = new TagOps(tab.Session.Runner);
        var dialog = new NewTagDialog(
            shortSha,
            subject,
            remote,
            existingTags,
            (name, token) => tagOps.IsValidNameAsync(tab.RepoPath, name, token));
        var result = await ShowTabDialogAsync<NewTagDialogResult?>(tab, dialog);
        if (result is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(result.Name))
        {
            await ShowTabDialogAsync(tab, new ErrorDialog("New tag", "Tag name is required."));
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Create tag",
            (output, token) => tab.CreateTagAsync(
                result.Name,
                sha,
                result.Message,
                remote ?? string.Empty,
                result.PushToRemote,
                output,
                token));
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
        AddAction("Checkout (detached HEAD)", () => CheckoutTagDetachedAsync(tab, tagName, item.Sha));
        AddAction(
            "New branch from tag...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, item.Sha, $"From tag: {tagName}"));
        AddAction(
            remote is null ? "Push tag" : $"Push to {remote}",
            async () =>
            {
                if (remote is null)
                {
                    return;
                }

                await RunProgressCommandAsync(
                    tab,
                    "Push tag",
                    (output, token) => tab.PushTagAsync(tagName, remote, output, token),
                    kind: ProgressKind.Network);
            },
            isEnabled: remote is not null);
        AddAction("Copy name", () => CopyTextAsync(tagName));
        AddAction("Delete...", () => DeleteTagWithDialogAsync(tab, tagName, remote));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task CheckoutTagDetachedAsync(RepoTabViewModel tab, string tagName, string sha)
    {
        var ok = await new ConfirmDialog(
            "Checkout detached",
            $"Switch to detached HEAD at {tagName}?",
            null,
            "Checkout",
            dangerous: false).ShowDialog<bool>(this);
        if (!ok)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Checkout detached",
            (output, token) => tab.CheckoutDetachedAsync(sha, output, token));
    }

    private async Task DeleteTagWithDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string tagName)
    {
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        await DeleteTagWithDialogAsync(tab, tagName, remote);
    }

    private async Task DeleteTagWithDialogAsync(RepoTabViewModel tab, string tagName, string? remote)
    {
        var result = await ShowTabDialogAsync<DeleteTagDialogResult?>(tab, new DeleteTagDialog(tagName, remote));
        if (result is null)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Delete tag",
            (output, token) => tab.DeleteTagAsync(
                tagName,
                result.DeleteOnRemote,
                remote ?? string.Empty,
                output,
                token));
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

        AddAction("Checkout as local branch...", () => CheckoutRemoteBranchWithDialogAsync(tab, remoteBranchName));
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
            await CheckoutRemoteBranchWithDialogAsync(tab, item.Name);
        }, "Checkout remote branch");
    }

    private async Task CheckoutRemoteBranchWithDialogAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        var localBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var result = await ShowTabDialogAsync<CheckoutRemoteDialogResult?>(tab, new CheckoutRemoteDialog(
            remoteBranchName,
            // The remote can be removed from the config while its branches are still here.
            RemoteBranchName.LocalName((await tab.GetRemotesAsync()).Select(remote => remote.Name), remoteBranchName),
            localBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token)));
        if (result is null || string.IsNullOrWhiteSpace(result.LocalBranchName))
        {
            return;
        }

        if (result.CheckoutExisting && DataContext is MainWindowViewModel viewModel)
        {
            await RunProgressCommandAsync(
                tab,
                "Checkout remote branch",
                (_, token) => viewModel.CheckoutBranchAsync(tab, result.LocalBranchName, token));
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Checkout remote branch",
            (output, token) => tab.CheckoutRemoteAsLocalAsync(
                result.LocalBranchName,
                remoteBranchName,
                output,
                result.Track,
                token));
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
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var dialog = new StashDialog();
            var result = await dialog.ShowDialog<StashDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            await RunProgressCommandAsync(
                tab,
                "Stashing",
                (output, token) => tab.CreateStashAsync(result.Message, result.IncludeUntracked, output, token));
        }, "Stash");
    }

    private async void OnStashEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StashEntry entry }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            await RunDialogCommandAsync(() => ShowStashDiffAsync(tab, entry), "Stash");
        }
    }

    private async Task ShowStashDiffAsync(RepoTabViewModel tab, StashEntry entry)
    {
        try
        {
            var files = await new StashOps(tab.Session.Runner).ReadDiffAsync(tab.RepoPath, entry.Sha);
            var lines = tab.PreviewDiff(files, "No changes.");

            await ShowTabDialogAsync(tab, new DiffPreviewDialog("Stash diff", entry.Display, lines));
        }
        catch (GitException exception)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog("Stash diff", FormatError(exception)));
        }
    }

    private void OnStashContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: StashEntry entry } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        ShowStashContextMenu(button, entry, tab, showAtPointer: true);
    }

    private void ShowStashContextMenu(
        Button button,
        StashEntry entry,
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

        void AddCommand(string header, Func<Action<string>, CancellationToken, Task<string?>> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(() => RunProgressCommandAsync(tab, header, action), header);
            flyout.Items.Add(item);
        }

        AddAction("Show changes", () => ShowStashDiffAsync(tab, entry));
        AddCommand("Apply", (output, token) => tab.ApplyStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
        AddCommand("Pop", (output, token) => tab.PopStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
        AddAction("Drop...", async () =>
        {
            var confirm = await new ConfirmDialog(
                "Drop stash",
                $"Drop {entry.RefName}: {entry.Message}?",
                "Woodpile keeps a backup. You can restore it in Actions > Backups…",
                "Drop stash",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunProgressCommandAsync(tab, "Drop stash", (output, token) => tab.DropStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
            }
        });
        flyout.ShowAt(button, showAtPointer: showAtPointer);
    }
}
