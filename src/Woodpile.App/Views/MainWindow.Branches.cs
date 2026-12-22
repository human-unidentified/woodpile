using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async Task RenameBranchWithPromptAsync(RepoTabViewModel tab, BranchItem branch)
    {
        var newName = await new TextPromptDialog("Rename branch", $"New name for '{branch.Name}':", branch.Name, "Rename")
            .ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Rename branch",
            (output, token) => tab.RenameBranchAsync(branch.Name, newName, output, token));
    }

    private async Task DeleteBranchWithConfirmationAsync(RepoTabViewModel tab, BranchItem branch)
    {
        if (branch.IsCurrent)
        {
            await new ErrorDialog("Delete", "Cannot delete the current branch.").ShowDialog(this);
            return;
        }

        var merged = await new WorktreeOps(tab.Session.Runner).IsBranchMergedAsync(tab.RepoPath, branch.Name, "HEAD");
        var confirm = await new ConfirmDialog(
            merged ? "Delete branch" : "Force delete branch",
            merged ? $"Delete branch \"{branch.Name}\"?" : $"Branch '{branch.Name}' is not fully merged. Delete it anyway?",
            null,
            merged ? "Delete branch" : "Force delete",
            dangerous: true).ShowDialog<bool>(this);
        if (!confirm)
        {
            return;
        }

        await RunProgressCommandAsync(tab, merged ? "Delete" : "Force delete", (output, token) =>
            tab.DeleteBranchAsync(branch.Name, !merged, output, token));
    }

    private async Task TrackBranchFromPromptAsync(
        RepoTabViewModel tab,
        BranchItem branch,
        IReadOnlyList<RemoteItem> remotes)
    {
        var initial = !string.IsNullOrWhiteSpace(branch.Upstream)
            ? branch.Upstream
            : remotes.Count > 0 ? $"{remotes[0].Name}/{branch.Name}" : branch.Name;
        var value = await new TextPromptDialog(
            "Track remote branch",
            "Remote branch (remote/name):",
            initial, "Track").ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        value = value.Trim();
        if (!TrySplitUpstream(value, out _, out _))
        {
            await new ErrorDialog(
                "Track remote branch",
                "Enter a remote branch as remote/name.").ShowDialog(this);
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Track remote branch",
            (output, token) => tab.TrackBranchAsync(branch.Name, value, output, token));
    }

    private async Task CreatePullRequestAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string remote,
        string sourceBranch,
        IReadOnlyList<RefInfo> refs)
    {
        try
        {
            var remoteUrl = await new RemoteOps(tab.Session.Runner).ReadRemoteUrlAsync(tab.RepoPath, remote);
            var webUrl = RemoteOps.ToWebUrl(remoteUrl);
            if (string.IsNullOrEmpty(webUrl))
            {
                await new ErrorDialog("Create pull request", "No web remote URL found for this repository.").ShowDialog(this);
                return;
            }

            var baseBranch = ResolveBaseBranchName(viewModel, tab, refs);
            if (string.Equals(sourceBranch, baseBranch, StringComparison.Ordinal))
            {
                await new ErrorDialog(
                    "Create pull request",
                    $"\"{sourceBranch}\" is the base branch. Choose another branch for the pull request.").ShowDialog(this);
                return;
            }

            var url = RemoteOps.ToPullRequestUrl(webUrl, sourceBranch, baseBranch);
            await RunShellActionAsync("Create pull request", () => _platformShell.OpenUrl(url));
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Create pull request", FormatError(exception)).ShowDialog(this);
        }
    }

    private static PullStrategy ResolvePullStrategy(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var behavior = viewModel.GetRepositorySettings(tab.RepoPath).PullBehavior;
        if (string.Equals(behavior, "merge", StringComparison.OrdinalIgnoreCase))
        {
            return PullStrategy.Merge;
        }

        if (string.Equals(behavior, "rebase", StringComparison.OrdinalIgnoreCase))
        {
            return PullStrategy.Rebase;
        }

        return PullStrategy.FastForwardOnly;
    }

    private static string ResolveBaseBranchName(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        IReadOnlyList<RefInfo> refs)
    {
        var configured = viewModel.GetRepositoryBaseBranch(tab.RepoPath);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var auto = new[] { "develop", "main", "master" }.FirstOrDefault(candidate =>
            refs.Any(reference => reference.Kind == RefKind.LocalBranch
                && string.Equals(reference.Name, candidate, StringComparison.Ordinal)));
        return auto ?? "main";
    }

    private static bool TrySplitUpstream(string upstream, out string remote, out string remoteBranch)
    {
        var slash = upstream.IndexOf('/');
        if (slash <= 0 || slash == upstream.Length - 1)
        {
            remote = string.Empty;
            remoteBranch = string.Empty;
            return false;
        }

        remote = upstream[..slash];
        remoteBranch = upstream[(slash + 1)..];
        return true;
    }

    private static string GetShortRemoteBranchName(string name)
    {
        var slash = name.IndexOf('/');
        return slash >= 0 && slash < name.Length - 1 ? name[(slash + 1)..] : name;
    }

    private static IBrush? LookupBrush(string key)
    {
        if (Application.Current is { } app
            && app.TryFindResource(key, app.ActualThemeVariant, out var value)
            && value is IBrush brush)
        {
            return brush;
        }

        return null;
    }

    private async void OnCreateBranchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await OpenCreateBranchDialogAsync(viewModel, tab);
            }
        }, "Create branch");
    }

    private void OnBranchPickerClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(BranchButton);

    private void ShowBranchPicker(Button? button)
    {
        if (button is null
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var entries = new List<BranchPickEntry>();
        foreach (var branch in tab.Branches)
        {
            if (branch.IsCurrent || string.IsNullOrEmpty(branch.Name))
            {
                continue;
            }

            var name = branch.Name;
            entries.Add(new BranchPickEntry(name, async () =>
                await RunProgressCommandAsync(tab, "Checkout", (_, token) => viewModel.CheckoutBranchAsync(tab, name, token))));
        }

        foreach (var remote in tab.RemoteBranches)
        {
            if (string.IsNullOrEmpty(remote.Sha))
            {
                continue;
            }

            var sha = remote.Sha;
            var name = string.IsNullOrEmpty(remote.Name) ? remote.Label.Trim() : remote.Name;
            entries.Add(new BranchPickEntry($"Remote: {name}", async () => await tab.SelectCommitByShaAsync(sha)));
        }

        entries.Add(new BranchPickEntry("New branch...", async () => await OpenCreateBranchDialogAsync(viewModel, tab)));
        entries.Add(new BranchPickEntry("New worktree...", async () => await OpenCreateWorktreeDialogAsync(viewModel, tab, null, null)));
        ShowPickerFlyout(button, entries, "Search branches...");
    }

    private async void OnMergeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var anchor = sender as Button ?? BranchButton;
            try
            {
                var refs = await tab.Session.ReadRefsAsync();
                var entries = new List<BranchPickEntry>();
                foreach (var reference in refs
                             .Where(reference => reference.Kind == RefKind.LocalBranch
                                 && !reference.IsCurrent
                                 && !string.Equals(reference.Name, tab.BranchName, StringComparison.Ordinal))
                             .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var name = reference.Name;
                    entries.Add(new BranchPickEntry(name, () => ConfirmAndMergeBranchAsync(tab, name)));
                }

                foreach (var reference in refs
                             .Where(reference => reference.Kind == RefKind.RemoteBranch
                                 && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
                             .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var name = reference.Name;
                    entries.Add(new BranchPickEntry($"Remote: {name}", () => ConfirmAndMergeBranchAsync(tab, name)));
                }

                if (entries.Count == 0)
                {
                    await new ErrorDialog("Merge", "No branches available to merge.").ShowDialog(this);
                    return;
                }

                ShowPickerFlyout(anchor, entries, "Search branches...");
            }
            catch (GitException exception)
            {
                await new ErrorDialog("Merge", FormatError(exception)).ShowDialog(this);
            }
        }, "Merge");
    }

    private async Task ConfirmAndMergeBranchAsync(RepoTabViewModel tab, string sourceRef, string? sourceLabel = null)
    {
        var dialog = new MergeDialog(sourceLabel ?? sourceRef, tab.BranchName);
        var result = await dialog.ShowDialog<MergeDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            "Merging",
            (output, token) => tab.MergeBranchAsync(sourceRef, result.Mode, output, token));
    }

    private void ShowPickerFlyout(Button? button, IReadOnlyList<BranchPickEntry> entries, string placeholder)
    {
        if (button is null)
        {
            return;
        }

        var searchBox = new TextBox
        {
            PlaceholderText = placeholder,
            Margin = new Thickness(0, 0, 0, UiTokens.Space(8)),
        };
        var listBox = new ListBox { MaxHeight = 300, MinWidth = 320 };
        listBox[!ListBox.PaddingProperty] = new DynamicResourceExtension("WpScrollBarGutter");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Children = { searchBox, listBox },
            },
        };
        var visibleEntries = new List<BranchPickEntry>();

        void Refresh(string? filter)
        {
            var text = filter?.Trim() ?? string.Empty;
            visibleEntries = entries
                .Where(entry => text.Length == 0 || entry.Display.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();
            listBox.ItemsSource = visibleEntries.Select(entry => entry.Display).ToList();
            listBox.SelectedIndex = -1;
        }

        async Task ActivateAsync(BranchPickEntry entry)
        {
            flyout.Hide();
            await entry.Action();
        }

        async Task ActivateSelectedAsync()
        {
            if (visibleEntries.Count == 0)
            {
                return;
            }

            var index = listBox.SelectedIndex;
            if (index < 0 || index >= visibleEntries.Count)
            {
                index = 0;
            }

            await ActivateAsync(visibleEntries[index]);
        }

        searchBox.TextChanged += (_, _) => Refresh(searchBox.Text);
        listBox.Tapped += async (_, e) => await RunUiAsync(async () =>
        {
            if (e.Source is not Control { DataContext: string } || listBox.SelectedIndex < 0)
            {
                return;
            }

            await ActivateSelectedAsync();
        }, "Branch picker");
        async void OnPickerKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            await RunUiAsync(ActivateSelectedAsync, "Branch picker");
        }

        searchBox.KeyDown += OnPickerKeyDown;
        listBox.KeyDown += OnPickerKeyDown;
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() => searchBox.Focus());

        Refresh(string.Empty);
        flyout.ShowAt(button);
    }

    private async Task OpenCreateBranchDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string? startBranch = null,
        string? startLabel = null)
    {
        var selected = startBranch is null ? tab.SelectedCommit : null;
        var existingBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var dialog = new BranchDialog(
            selected?.ShortSha,
            selected?.Subject,
            startBranch,
            startLabel,
            existingBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token));
        var result = await dialog.ShowDialog<BranchDialogResult?>(this);
        if (result is null || string.IsNullOrWhiteSpace(result.Name))
        {
            return;
        }

        var startPoint = result.UseSelectedCommit ? selected?.Sha : startBranch;
        await RunProgressCommandAsync(tab, "Create branch", (_, token) =>
            viewModel.CreateBranchAsync(tab, result.Name, result.Checkout, startPoint, token));
    }

    private void OnSwitchBranchClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(BranchButton);
}
