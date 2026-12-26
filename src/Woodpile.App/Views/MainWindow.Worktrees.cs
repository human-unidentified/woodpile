using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void OnWorktreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: WorktreeItem item } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true, string? disabledTip = null)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (!isEnabled && disabledTip is not null)
            {
                ToolTip.SetTip(menuItem, disabledTip);
                ToolTip.SetShowOnDisabled(menuItem, true);
            }

            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        void AddCommand(
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action,
            bool closeOnSuccess = false)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(
                () => RunProgressCommandAsync(tab, header, action, closeOnSuccess: closeOnSuccess),
                header);
            flyout.Items.Add(menuItem);
        }

        var worktreeFlow = viewModel.Worktree;
        AddAction("Open tab", () => viewModel.OpenWorktreeTabAsync(item.Path));
        AddAction(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(item.Path)));
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        AddAction(openEditorLabel, () => RunShellActionAsync(openEditorLabel, () => _platformShell.OpenInEditor(viewModel.EditorCommand, item.Path)));
        AddAction("Open terminal", () => RunShellActionAsync("Open terminal", () => _platformShell.OpenTerminal(item.Path, viewModel.TerminalCommand)));
        if (!string.IsNullOrEmpty(item.BranchName) && !string.Equals(item.BranchName, tab.BranchName, StringComparison.Ordinal))
        {
            AddCommand(
                $"Merge {item.BranchName} into current",
                (output, token) => tab.MergeBranchAsync(item.BranchName, MergeMode.Default, output, token));
        }

        if (!item.IsMain && !string.IsNullOrEmpty(item.BranchName))
        {
            AddAction("Show diff against base", () => worktreeFlow.ShowDiffAgainstBaseAsync(tab, item));
        }

        AddAction("Edit labels...", () => RunUiAsync(() => worktreeFlow.EditLabelsAsync(tab, item), "Worktree labels"));
        if (!item.IsMain && !item.IsPrunable)
        {
            AddCommand(
                item.IsLocked ? "Unlock worktree" : "Lock worktree",
                (output, token) => tab.SetWorktreeLockedAsync(item.Path, !item.IsLocked, output, token),
                closeOnSuccess: true);
        }

        if (tab.HasPrunableWorktrees)
        {
            AddCommand("Prune missing worktrees", (output, token) => tab.PruneWorktreesAsync(output, token));
        }

        if (!item.IsMain && !item.IsPrunable)
        {
            AddAction(
                "Delete worktree...",
                () => RunUiAsync(() => worktreeFlow.DeleteAsync(tab, item), "Remove worktree"),
                isEnabled: !viewModel.HasRunningOperationForPath(item.Path),
                disabledTip: DisabledActionRules.WorktreeTabBusyHint);
        }

        flyout.ShowAt(button, showAtPointer: true);
    }

    private async Task RunShellActionAsync(string title, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            await new ErrorDialog(title, exception.Message).ShowDialog(this);
        }
    }

    private async void OnPruneWorktreesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await RunProgressCommandAsync(tab, "Prune worktrees", (output, token) => tab.PruneWorktreesAsync(output, token));
            }
        }, "Prune worktrees");
    }

    private async void OnCreateWorktreeClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Worktree.CreateAsync(tab);
            }
        }, "Create worktree");
    }

    private static string FormatError(Exception exception) => UiErrors.Format(exception);

    private async void OnUpdateSubmodulesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunProgressCommandAsync(tab, "Updating submodules", (output, token) => tab.UpdateSubmodulesAsync(output, token));
            }
        }, "Update submodules");
    }

    private async void OnSubmoduleDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Button { DataContext: SubmoduleItem item })
            {
                return;
            }

            e.Handled = true;
            await OpenSubmoduleAsync(viewModel, tab, item);
        }, "Submodule");
    }

    private void OnSubmoduleContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: SubmoduleItem item } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        var fullPath = GetSubmoduleFullPath(tab, item);
        AddAction("Open", () => OpenSubmoduleAsync(viewModel, tab, item));
        AddAction(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(fullPath)));
        AddAction("Copy path", () => CopyTextAsync(fullPath));
        flyout.ShowAt(button, showAtPointer: true);
    }

    private async Task OpenSubmoduleAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, SubmoduleItem item)
    {
        if (item.IsUninitialized)
        {
            var confirm = await new ConfirmDialog(
                "Submodule not initialized",
                $"Submodule '{item.Path}' is not initialized.",
                "Run Update submodules to initialize it?",
                "Update submodules",
                dangerous: false).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunProgressCommandAsync(tab, "Updating submodules", (output, token) => tab.UpdateSubmodulesAsync(output, token));
            }

            return;
        }

        await viewModel.OpenWorktreeTabAsync(GetSubmoduleFullPath(tab, item));
    }

    private static string GetSubmoduleFullPath(RepoTabViewModel tab, SubmoduleItem item) =>
        Path.Combine(
            tab.RepoPath,
            item.Path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private async void OnWorktreeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel
                && sender is Button { DataContext: WorktreeItem item })
            {
                await viewModel.OpenWorktreeTabAsync(item.Path);
            }
        }, "Open worktree");
    }
}
