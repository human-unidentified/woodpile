using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Shell;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    internal async void OnFetchClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Fetch.RunAsync(tab);
            }
        }, "Fetch");
    }

    internal async void OnPullClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunDialogCommandAsync(() => viewModel.Pull.RunAsync(tab), "Pull");
        }
    }

    internal async void OnUpdateAllClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunDialogCommandAsync(() => viewModel.UpdateAll.RunAsync(tab), "Update all branches");
        }
    }

    internal async void OnFetchAllClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunDialogCommandAsync(() => viewModel.Fetch.RunAllAsync(tab), "Fetch all");
        }
    }

    internal async void OnPushClick(object? sender, RoutedEventArgs e)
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
                await viewModel.Conflicts.AbortAsync(tab);
            }
        }, "Abort operation");
    }

    private async void OnOperationSkipClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Conflicts.SkipAsync(tab);
            }
        }, "Skip operation");
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Conflicts.ContinueAsync(tab);
            }
        }, "Continue operation");
    }

    private async void OnConflictOursClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UseOursAsync(tab, item);
            }
        }, "Resolve conflict");
    }

    private async void OnConflictTheirsClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UseTheirsAsync(tab, item);
            }
        }, "Resolve conflict");
    }

    private async void OnConflictUndoClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UndoResolvedAsync(tab, item);
            }
        }, "Undo resolve");
    }

    private async void OnConflictResolveClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.MarkResolvedAsync(tab, item);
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

    internal async void OnRemoteClick(object? sender, RoutedEventArgs e)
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

    internal void OnShowChangesClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.ShowWorkspace(changes: true);
        }
    }

    internal void OnShowHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.ShowWorkspace(changes: false);
        }
    }

    private void OnStageAllClick(object? sender, RoutedEventArgs e) => ChangesOverlay.OnStageAllClick(sender, e);

    private void OnChangeToggleStageClick(object? sender, RoutedEventArgs e) => ChangesOverlay.OnChangeToggleStageClick(sender, e);

    internal async void OnDiscardToolbarClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (tab.IsChangesView)
            {
                var (selectedItems, fromFolder) = ChangesOverlay.ActionFiles(tab);
                if (selectedItems.Count > 0)
                {
                    await ChangesOverlay.DiscardSelectedChangeAsync(tab, selectedItems, fromFolder);
                    return;
                }
            }

            if (tab.ChangesCount <= 0)
            {
                return;
            }

            var paths = DiscardTargets.ForAll(tab.StagedChanges.Concat(tab.UnstagedChanges));
            var newFiles = await tab.ReadNewFilesAsync(paths);
            var shown = await tab.ReadStampsAsync(paths, tab.StagedChanges.Concat(tab.UnstagedChanges));
            var lost = DiscardTargets.CountWithLostEdits(tab.StagedChanges.Concat(tab.UnstagedChanges), newFiles);
            var detail = DiscardQuestion.AllDetail(lost, newFiles.Count, PlatformShell.TrashName);
            var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
                "Discard all changes",
                "Discard ALL changes in the working copy?",
                DiscardQuestion.WithHiddenChanges(detail, tab.DiffWhitespace, lost),
                "Discard all",
                dangerous: true));
            if (confirm)
            {
                await RunProgressCommandAsync(tab, ProgressTitle.For("Discard all"), (output, token) => tab.DiscardAllChangesAsync(paths, newFiles, shown, output, token));
            }
        }, "Discard");
    }
}
