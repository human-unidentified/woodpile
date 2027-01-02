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
    internal async Task RenameBranchWithPromptAsync(RepoTabViewModel tab, BranchItem branch)
    {
        var newName = await new RenameBranchDialog(branch.Name, await tab.GetLocalBranchNamesAsync(), (name, token) =>
            new BranchOps(tab.Session.Runner).IsValidNameAsync(tab.RepoPath, name, token)).ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            ProgressTitle.For("Rename branch"),
            (output, token) => tab.RenameBranchAsync(branch.Name, newName, output, token));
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
        if (!RemoteBranchName.IsRemoteBranch(await tab.Session.ReadRefsAsync(), remotes.Select(remote => remote.Name), value))
        {
            await new ErrorDialog(
                "Track remote branch",
                "Enter a remote branch as remote/name.").ShowDialog(this);
            return;
        }

        await RunProgressCommandAsync(
            tab,
            ProgressTitle.For("Track remote branch"),
            (output, token) => tab.TrackBranchAsync(branch.Name, value, output, token));
    }

    private async Task CreatePullRequestAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string remote,
        string sourceBranch)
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

            var baseBranch = ResolveBaseBranchName(viewModel, tab);
            var url = RemoteOps.ToPullRequestUrl(webUrl, sourceBranch, baseBranch);
            await RunShellActionAsync("Create pull request", () => _platformShell.OpenUrl(url));
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Create pull request", FormatError(exception)).ShowDialog(this);
        }
    }

    private static string ResolveBaseBranchName(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab)
    {
        return PullRequestBranchRule.ResolveBaseBranch(
            viewModel.GetRepositoryBaseBranch(tab.RepoPath),
            tab.LocalBranchNames);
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

    internal async void OnCreateBranchClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Branches.CreateAsync(tab);
            }
        }, "Create branch");
    }

    internal void ShowBranchPicker(Button? button)
    {
        if (button is null
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var entries = new List<BranchPickEntry>();
        foreach (var branch in tab.AllBranches)
        {
            if (branch.IsCurrent)
            {
                continue;
            }

            var name = branch.Name;
            if (tab.WorktreeList.WorktreeOf(name) is { } worktree)
            {
                entries.Add(new BranchPickEntry($"{name} (open worktree)", () => viewModel.OpenBranchWorktreeAsync(worktree)));
                continue;
            }

            entries.Add(new BranchPickEntry(name, async () =>
                await RunProgressCommandAsync(tab, ProgressTitle.For("Checkout"), (_, token) => viewModel.CheckoutBranchAsync(tab, name, token))));
        }

        foreach (var (name, sha) in tab.AllRemoteRefs)
        {
            entries.Add(new BranchPickEntry($"Remote: {name}", async () => await tab.SelectCommitByShaAsync(sha)));
        }

        entries.Add(new BranchPickEntry("New branch...", async () => await viewModel.Branches.CreateAsync(tab)));
        entries.Add(new BranchPickEntry("New worktree...", async () => await viewModel.Worktree.CreateAsync(tab)));
        ShowPickerFlyout(button, entries, "Search branches...");
    }

    internal async void OnMergeClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            if (await viewModel.Merge.ReadCandidatesAsync(tab) is { } candidates)
            {
                var anchor = sender is Button { IsEffectivelyVisible: true } button
                    ? button
                    : sender is ToolbarButton && ToolbarHost.MoreButton.IsEffectivelyVisible ? ToolbarHost.MoreButton : StatusBarHost.BranchButton;
                var entries = candidates
                    .Select(candidate => new BranchPickEntry(candidate.Label, () => viewModel.Merge.ConfirmAndMergeAsync(tab, candidate.SourceRef)))
                    .ToList();
                ShowPickerFlyout(anchor, entries, "Search branches...");
            }
        }, "Merge");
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
        listBox.Tapped += async (_, e) => await RunDialogCommandAsync(async () =>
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
            await RunDialogCommandAsync(ActivateSelectedAsync, "Branch picker");
        }

        searchBox.KeyDown += OnPickerKeyDown;
        listBox.KeyDown += OnPickerKeyDown;
        if (ReferenceEquals(button, StatusBarHost.BranchButton))
        {
            flyout.Placement = PlacementMode.TopEdgeAlignedLeft;
        }

        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() => searchBox.Focus());

        Refresh(string.Empty);
        flyout.ShowAt(button);
    }

    private void OnSwitchBranchClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(StatusBarHost.BranchButton);
}
