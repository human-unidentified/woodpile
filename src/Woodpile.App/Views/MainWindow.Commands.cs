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
        await RunDialogCommandAsync(async () =>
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
            await RunDialogCommandAsync(() => viewModel.Pull.RunAsync(tab), "Pull");
        }
    }

    private async void OnPushClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunDialogCommandAsync(() => viewModel.Push.RunForCurrentBranchAsync(tab), "Push");
        }
    }

    private async void OnOperationAbortClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Operations.ConfirmAndAbortAsync(tab);
            }
        }, "Abort operation");
    }

    private async void OnOperationSkipClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                var shown = tab.ShownOperation;
                var operation = tab.SkipOperationNoun;
                var loss = operation == "commit"
                    ? "Resolved conflicts and all uncommitted changes in tracked files are lost."
                    : "All edits in the conflicted files and all staged changes are lost.";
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

                await RunProgressCommandAsync(tab, "Skip", (output, token) => tab.SkipOperationAsync(shown, output, token));
            }
        }, "Skip operation");
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                var shown = tab.ShownOperation;
                await RunProgressCommandAsync(tab, "Continue", (output, token) => tab.ContinueOperationAsync(shown, output, token));
            }
        }, "Continue operation");
    }

    private async Task ResolveConflictAsync(ConflictFileItem item, string action)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            var shown = tab.ShownOperation;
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
                    await ShowTabDialogAsync(tab, new ErrorDialog("Resolve conflict", exception.Message));
                    return;
                }

                if (hasConflictMarkers)
                {
                    var confirm = await ConfirmConflictMarkersAsync(
                        tab,
                        $"\"{item.Path}\" still contains conflict markers. Mark it resolved anyway?",
                        "Resolve anyway");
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
                (_, token) => action == "resolved"
                    ? tab.MarkConflictResolvedAsync(item.Path, shown, allowConflictMarkers, token)
                    : tab.TakeConflictSideAsync(item.Path, action == "ours", shown, token));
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
            await ShowTabDialogAsync(tab, new ErrorDialog("Resolve conflict", ViewErrors.Failed("Could not read the conflict.", exception)));
            return false;
        }

        var side = action == "ours" ? "our" : "their";
        var sideExists = action == "ours" ? sides.HasOurs : sides.HasTheirs;
        var (question, confirmText) = sideExists
            ? ($"Replace the file with {side} version?", action == "ours" ? "Use ours" : "Use theirs")
            : ($"Delete the file? {(action == "ours" ? "Our" : "Their")} side deleted it.", "Delete file");
        return await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
            "Resolve conflict",
            question,
            $"Your edits in \"{item.Path}\" are lost.",
            confirmText,
            dangerous: true));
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
                viewModel.StatusMessage = ViewErrors.Failed("Could not open the editor. Check the editor command in Settings.", exception);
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
                await new ErrorDialog("Remote failed", UiErrors.Format(exception)).ShowDialog(this);
            }
        }, "Remote");
    }
}
