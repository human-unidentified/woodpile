using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnFetchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var dialog = new FetchDialog(
                viewModel.FetchFromAllRemotes,
                viewModel.FetchPrune,
                viewModel.FetchAllTags,
                viewModel.FetchOverwriteTags);
            var result = await dialog.ShowDialog<FetchDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            viewModel.FetchFromAllRemotes = result.FetchAllRemotes;
            viewModel.FetchPrune = result.Prune;
            viewModel.FetchAllTags = result.FetchAllTags;
            viewModel.FetchOverwriteTags = result.ForceTags;
            viewModel.PersistPreferences();
            var options = new FetchOptions(result.FetchAllRemotes, result.Prune, result.FetchAllTags, result.ForceTags);
            await RunProgressCommandAsync(tab, "Fetching", (output, token) => tab.FetchAsync(options, output, token), kind: ProgressKind.Network);
        }, "Fetch");
    }

    private async void OnPullClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => ShowPullDialogAsync(viewModel, tab), "Pull");
        }
    }

    private async Task ShowPullDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string? selectedRemoteBranch = null)
    {
        var remotes = await tab.GetRemotesAsync();
        if (remotes.Count == 0)
        {
            await new ErrorDialog("Pull", "No remote repository configured.").ShowDialog(this);
            return;
        }

        var selectedRemote = selectedRemoteBranch is null
            ? null
            : remotes.Where(remote => selectedRemoteBranch.StartsWith(remote.Name + "/", StringComparison.Ordinal))
                .OrderByDescending(remote => remote.Name.Length)
                .FirstOrDefault();
        if (selectedRemoteBranch is not null && selectedRemote is null)
        {
            await new ErrorDialog("Pull", "The selected branch has no configured remote.").ShowDialog(this);
            return;
        }

        var defaultRemote = selectedRemote?.Name ?? (remotes.Any(remote => remote.Name == viewModel.PullRemote)
            ? viewModel.PullRemote
            : remotes[0].Name);
        var selectedBranch = selectedRemoteBranch?[(defaultRemote.Length + 1)..];
        var branches = (await tab.GetCachedRemoteBranchNamesAsync(defaultRemote)).ToList();
        if (selectedBranch is not null && !branches.Contains(selectedBranch, StringComparer.Ordinal))
        {
            branches.Add(selectedBranch);
        }

        if (branches.Count == 0)
        {
            branches.Add(tab.BranchName);
        }

        var defaultBranch = selectedBranch
            ?? (branches.Contains(tab.BranchName, StringComparer.Ordinal) ? tab.BranchName : branches[0]);
        var repositoryBehavior = viewModel.GetRepositorySettings(tab.RepoPath).PullBehavior;
        var rebase = viewModel.PullRebase
            || string.Equals(repositoryBehavior, "rebase", StringComparison.OrdinalIgnoreCase);
        var fastForwardOnly = !rebase
            && !string.Equals(repositoryBehavior, "merge", StringComparison.OrdinalIgnoreCase);

        var dialog = new PullDialog(
            remotes,
            branches,
            tab.BranchName,
            defaultRemote,
            defaultBranch,
            viewModel.PullCommitMerged,
            viewModel.PullIncludeMessages,
            viewModel.PullNoFastForward,
            rebase,
            fastForwardOnly,
            remote => tab.ListRemoteHeadsAsync(remote),
            behind: selectedRemoteBranch is null && tab.HasBehind ? tab.Behind : null);
        var result = await dialog.ShowDialog<PullDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        viewModel.PullRemote = result.Remote;
        viewModel.PullCommitMerged = result.CommitMerged;
        viewModel.PullIncludeMessages = result.IncludeMessages;
        viewModel.PullNoFastForward = result.NoFastForward;
        viewModel.PullRebase = result.Rebase;
        viewModel.PersistPreferences();
        var options = new PullOptions(
            result.Remote,
            result.RemoteBranch,
            result.CommitMerged,
            result.IncludeMessages,
            result.NoFastForward,
            result.Rebase,
            result.FastForwardOnly);
        var pullDetail = $"{result.Remote}/{result.RemoteBranch} into {tab.BranchName}";
        await RunProgressCommandAsync(tab, "Pulling", (output, token) => tab.PullAsync(options, output, token), pullDetail, kind: options.Rebase ? ProgressKind.Rewrite : ProgressKind.Local);
    }

    private async void OnPushClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await ShowPushDialogAsync(viewModel, tab, tab.BranchName);
        }
    }

    private async Task ShowPushDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string localBranch,
        string? selectedRemote = null)
    {
        await RunUiAsync(async () =>
        {
            var remotes = await tab.GetRemotesAsync();
            if (remotes.Count == 0)
            {
                await new ErrorDialog("Push", "No remote repository configured.").ShowDialog(this);
                return;
            }

            var defaultRemote = string.IsNullOrWhiteSpace(selectedRemote)
                ? await tab.ResolveRemoteAsync(viewModel.PushRemote) ?? remotes[0].Name
                : remotes.Any(remote => remote.Name == selectedRemote)
                    ? selectedRemote
                    : remotes[0].Name;
            var defaultRemoteBranch = localBranch == tab.BranchName
                ? ResolveRemoteBranch(tab.Upstream, defaultRemote, localBranch)
                : localBranch;
            var dialog = new PushDialog(
                remotes,
                localBranch,
                defaultRemoteBranch,
                defaultRemote,
                viewModel.PushTrack,
                viewModel.PushAllTags,
                ahead: localBranch == tab.BranchName && tab.HasAhead ? tab.Ahead : null);
            var result = await dialog.ShowDialog<PushDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            if (string.IsNullOrEmpty(result.Remote))
            {
                await new ErrorDialog("Push", "Choose a remote repository.").ShowDialog(this);
                return;
            }

            if (result.ForcePush)
            {
                var confirm = await new ConfirmDialog(
                    "Force push",
                    $"Force push '{result.LocalBranch}' to '{result.Remote}'?",
                    "Commits on the remote that you do not have locally are lost.",
                    "Force push",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }
            }

            viewModel.PushRemote = result.Remote;
            viewModel.PushTrack = result.Track;
            viewModel.PushAllTags = result.PushAllTags;
            viewModel.PersistPreferences();
            var options = new PushOptions(
                result.Remote,
                result.LocalBranch,
                result.RemoteBranch,
                result.Track,
                result.PushAllTags,
                result.ForcePush);
            await RunProgressCommandAsync(tab, "Pushing", (output, token) => tab.PushAsync(options, output, token), kind: ProgressKind.Network);
        }, "Push");
    }

    private static string ResolveRemoteBranch(string upstream, string remote, string localBranch)
    {
        if (!string.IsNullOrWhiteSpace(upstream))
        {
            if (upstream.StartsWith(remote + "/", StringComparison.Ordinal))
            {
                return upstream[(remote.Length + 1)..];
            }

            var slash = upstream.IndexOf('/');
            if (slash >= 0)
            {
                return upstream[(slash + 1)..];
            }
        }

        return localBranch;
    }

    private async void OnOperationAbortClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await ConfirmAndAbortOperationAsync(tab);
            }
        }, "Abort operation");
    }

    private async Task ConfirmAndAbortOperationAsync(RepoTabViewModel tab)
    {
        var operation = tab.AbortOperationName;
        // "git rebase --abort" and "--skip" also reset files that the rebase did not touch.
        var loss = operation == "rebase"
            ? "Resolved conflicts and all uncommitted changes in tracked files are lost."
            : $"Resolved conflicts and staged changes of this {operation} are lost.";
        var confirm = await new ConfirmDialog(
            $"Abort {operation}",
            $"Abort the {operation}?",
            loss,
            $"Abort {operation}",
            dangerous: true).ShowDialog<bool>(this);
        if (!confirm
            || tab.Progress.IsClosing
            || DataContext is not MainWindowViewModel { } current
            || !current.Tabs.Contains(tab))
        {
            return;
        }

        await RunProgressCommandAsync(tab, "Abort", (output, token) => tab.AbortOperationAsync(output, token));
    }

    private async void OnOperationSkipClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                var operation = tab.SkipOperationNoun;
                var loss = operation == "commit"
                    ? "Resolved conflicts and all uncommitted changes in tracked files are lost."
                    : "Resolved conflicts and staged changes of this operation are lost.";
                var confirm = await new ConfirmDialog(
                    $"Skip {operation}",
                    $"Skip this {operation}?",
                    $"The {operation} is dropped. {loss}",
                    $"Skip {operation}",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }

                await RunProgressCommandAsync(tab, "Skip", (output, token) => tab.SkipOperationAsync(output, token));
            }
        }, "Skip operation");
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await RunProgressCommandAsync(tab, "Continue", (output, token) => tab.ContinueOperationAsync(output, token));
            }
        }, "Continue operation");
    }

    private async Task ResolveConflictAsync(ConflictFileItem item, string action)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            var allowConflictMarkers = false;
            if (action == "resolved")
            {
                bool hasConflictMarkers;
                try
                {
                    hasConflictMarkers = await tab.HasConflictMarkersAsync(item.Path);
                }
                catch (Exception exception)
                {
                    await new ErrorDialog("Resolve conflict", exception.Message).ShowDialog(this);
                    return;
                }

                if (hasConflictMarkers)
                {
                    var confirm = await new ConfirmDialog(
                        "Resolve conflict",
                        $"\"{item.Path}\" still contains conflict markers. Mark it resolved anyway?",
                        null,
                        "Resolve anyway",
                        dangerous: true).ShowDialog<bool>(this);
                    if (!confirm)
                    {
                        return;
                    }

                    allowConflictMarkers = true;
                }
            }

            if (action is "ours" or "theirs" && !await ConfirmTakeSideAsync(tab, item, action))
            {
                return;
            }

            await RunProgressCommandAsync(
                tab,
                "Resolve conflict",
                (output, token) => tab.ResolveConflictAsync(item.Path, action, allowConflictMarkers, output, token));
        }
    }

    private async Task<bool> ConfirmTakeSideAsync(RepoTabViewModel tab, ConflictFileItem item, string action)
    {
        ConflictSides sides;
        try
        {
            sides = await tab.ReadConflictSidesAsync(item.Path);
        }
        catch (Exception exception)
        {
            await new ErrorDialog("Resolve conflict", UiErrors.Failed("Could not read the conflict.", exception)).ShowDialog(this);
            return false;
        }

        var side = action == "ours" ? "our" : "their";
        var sideExists = action == "ours" ? sides.HasOurs : sides.HasTheirs;
        var (question, confirmText) = sideExists
            ? ($"Replace the file with {side} version?", action == "ours" ? "Use ours" : "Use theirs")
            : ($"Delete the file? {(action == "ours" ? "Our" : "Their")} side deleted it.", "Delete file");
        return await new ConfirmDialog(
            "Resolve conflict",
            question,
            $"Your edits in \"{item.Path}\" are lost.",
            confirmText,
            dangerous: true).ShowDialog<bool>(this);
    }

    private async void OnConflictOursClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "ours");
            }
        }, "Resolve conflict");
    }

    private async void OnConflictTheirsClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "theirs");
            }
        }, "Resolve conflict");
    }

    private async void OnConflictUndoClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunProgressCommandAsync(tab, "Undo resolve", (output, token) => tab.UnresolveConflictAsync(item.Path, token));
                if (DataContext is MainWindowViewModel viewModel
                    && !tab.ConflictFiles.Any(file => file.IsOpen && file.Path == item.Path))
                {
                    viewModel.StatusMessage = $"Nothing to undo for {item.Path}.";
                }
            }
        }, "Undo resolve");
    }

    private async void OnConflictResolveClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "resolved");
            }
        }, "Resolve conflict");
    }

    private void OnConflictOpenEditorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConflictFileItem item }
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab)
        {
            try
            {
                _platformShell.OpenInEditor(viewModel.EditorCommand, Path.Combine(tab.RepoPath, item.Path));
            }
            catch (Exception exception)
            {
                viewModel.StatusMessage = UiErrors.Failed("Could not open the editor. Check the editor command in Settings.", exception);
            }
        }
    }

    private async void OnRemoteClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            try
            {
                var remoteUrl = await new Woodpile.Git.Ops.RemoteOps(tab.Session.Runner).ReadRemoteUrlAsync(tab.RepoPath);
                var webUrl = Woodpile.Git.Ops.RemoteOps.ToWebUrl(remoteUrl);
                if (string.IsNullOrEmpty(webUrl))
                {
                    await new ErrorDialog("Remote", "No web remote URL found for this repository.").ShowDialog(this);
                    return;
                }

                await RunShellActionAsync("Open remote", () => _platformShell.OpenUrl(webUrl));
            }
            catch (Woodpile.Git.Running.GitException exception)
            {
                await new ErrorDialog("Remote failed", exception.StandardError.Trim()).ShowDialog(this);
            }
        }, "Remote");
    }
}
