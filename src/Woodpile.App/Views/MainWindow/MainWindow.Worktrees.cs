using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    internal void OnWorktreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: WorktreeItem item } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);

        var worktreeFlow = viewModel.Worktree;
        menu.Item("Open tab", () => viewModel.OpenWorktreeTabAsync(item.Path));
        menu.Item(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(item.Path)));
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        menu.Item(openEditorLabel, () => RunShellActionAsync(openEditorLabel, () => _platformShell.OpenInEditor(viewModel.EditorCommand, item.Path)));
        menu.Item("Open terminal", () => RunShellActionAsync("Open terminal", () => _platformShell.OpenTerminal(item.Path, viewModel.TerminalCommand)));
        if (!string.IsNullOrEmpty(item.BranchName) && !string.Equals(item.BranchName, tab.Head.Branch, StringComparison.Ordinal))
        {
            var header = $"Merge {item.BranchName} into current";
            menu.Item(header, () => RunProgressCommandAsync(
                tab, ProgressTitle.For(header), (output, token) => tab.MergeBranchAsync(item.BranchName, MergeMode.Default, output, token)));
        }

        if (!item.IsMain && !string.IsNullOrEmpty(item.BranchName))
        {
            menu.Item("Show diff against base", () => worktreeFlow.ShowDiffAgainstBaseAsync(tab, item));
        }

        menu.Item("Edit labels...", () => RunUiAsync(() => worktreeFlow.EditLabelsAsync(tab, item), "Worktree labels"));
        if (!item.IsMain && !item.IsPrunable)
        {
            var header = item.IsLocked ? "Unlock worktree" : "Lock worktree";
            menu.Item(header, () => RunProgressCommandAsync(
                tab, ProgressTitle.For(header), (output, token) => tab.WorktreeList.SetWorktreeLockedAsync(item.Path, !item.IsLocked, output, token),
                closeOnSuccess: true));
        }

        if (tab.WorktreeList.HasPrunableWorktrees)
        {
            menu.Item("Prune missing worktrees", () => RunDialogCommandAsync(() => worktreeFlow.PruneAsync(tab), "Prune worktrees"));
        }

        if (!item.IsMain && !item.IsPrunable)
        {
            menu.Item(
                "Delete worktree...",
                () => RunUiAsync(() => worktreeFlow.DeleteAsync(tab, item), "Remove worktree"),
                isEnabled: !viewModel.HasRunningOperationForPath(item.Path),
                disabledTip: DisabledActionRules.WorktreeTabBusyHint);
        }

        flyout.ShowAt(button, showAtPointer: true);
    }

    internal Task OpenDocumentationAsync(string url) =>
        RunShellActionAsync("Open documentation", () => _platformShell.OpenUrl(url));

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

    internal async void OnPruneWorktreesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            await RunDialogCommandAsync(() => viewModel.Worktree.PruneAsync(tab), "Prune worktrees");
        }
    }

    internal async void OnCreateWorktreeClick(object? sender, RoutedEventArgs e)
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

    internal async void OnUpdateSubmodulesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            await RunDialogCommandAsync(() => viewModel.Submodule.UpdateAsync(tab), "Update submodules");
        }
    }

    internal async void OnSubmoduleDoubleTapped(object? sender, TappedEventArgs e)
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

    internal void OnSubmoduleContextRequested(object? sender, ContextRequestedEventArgs e)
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
        MenuBuilder.SetDefault((MenuItem)flyout.Items[^1]!, true);
        AddAction(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(fullPath)));
        AddAction("Copy path", () => CopyTextAsync(fullPath));
        flyout.ShowAt(button, showAtPointer: true);
    }

    internal async Task OpenSubmoduleAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, SubmoduleItem item)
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
                await RunDialogCommandAsync(() => viewModel.Submodule.UpdateAsync(tab), "Update submodules");
            }

            return;
        }

        await viewModel.OpenWorktreeTabAsync(GetSubmoduleFullPath(tab, item));
    }

    private static string GetSubmoduleFullPath(RepoTabViewModel tab, SubmoduleItem item) =>
        Path.Combine(
            tab.RepoPath,
            item.Path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    internal async void OnWorktreeClick(object? sender, RoutedEventArgs e)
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
