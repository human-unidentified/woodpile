using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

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
            AddAction("Show diff against base", () => ShowWorktreeDiffAsync(tab, item));
        }

        AddAction("Edit labels...", () => EditWorktreeMetadataAsync(viewModel, tab, item));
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
                () => DeleteWorktreeWithDialogAsync(viewModel, tab, item),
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

    private async Task EditWorktreeMetadataAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, WorktreeItem item)
    {
        await RunUiAsync(async () =>
        {
            var operations = new WorktreeOps(tab.Session.Runner);
            var current = await operations.ReadMetadataAsync(item.Path);
            var result = await ShowTabDialogAsync<WorktreeMetadata?>(tab, new WorktreeMetadataDialog(current));
            if (result is null)
            {
                return;
            }

            try
            {
                await tab.RunAndFinishAsync(async token =>
                {
                    var saved = await operations.UpdateMetadataAsync(item.Path, current, result, token);
                    if (!string.IsNullOrEmpty(item.BranchName) && result.Task != current.Task.Trim())
                    {
                        await operations.SetBranchDescriptionAsync(item.Path, item.BranchName, saved.Task, token);
                    }

                    viewModel.StatusMessage = $"Worktree labels updated: {item.Name}";
                }, CancellationToken.None);
            }
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (!ReferenceEquals(viewModel.ActiveTab, tab))
                {
                    // The status bar belongs to the active tab. Keep the error for this tab, like a refresh error.
                    viewModel.KeepStatusMessage(tab, $"Could not save the labels of {item.Name}. {FormatError(exception)}");
                    return;
                }

                await ShowTabDialogAsync(tab, new ErrorDialog("Worktree labels", FormatError(exception)));
            }
        }, "Worktree labels");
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

    private async Task DeleteWorktreeWithDialogAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, WorktreeItem item)
    {
        await RunUiAsync(async () =>
        {
            var operations = new WorktreeOps(tab.Session.Runner);
            var losses = new WorktreeLossReader(tab.Session.Runner);
            var folderExists = Directory.Exists(item.Path);
            var changes = (All: folderExists ? item.ChangesCount : 0, Files: folderExists ? item.ChangesCount : 0);
            string? baseBranch = null;
            string? mainPath = null;
            try
            {
                var worktrees = await operations.ListAsync(tab.RepoPath);
                var mainWorktree = worktrees.FirstOrDefault(worktree => worktree.IsMain);
                baseBranch = mainWorktree?.Branch;
                mainPath = mainWorktree?.Path;
            }
            catch (GitException exception)
            {
                (Application.Current as App)?.LogCritical("Delete worktree: list worktrees", exception);
            }

            if (string.IsNullOrWhiteSpace(baseBranch))
            {
                baseBranch = "HEAD";
            }

            mainPath = string.IsNullOrWhiteSpace(mainPath) ? GetMainRepositoryPath(tab) : mainPath;

            var branch = string.IsNullOrWhiteSpace(item.BranchName) ? null : item.BranchName;
            var branchMerged = branch is not null
                && await operations.IsBranchMergedAsync(tab.RepoPath, branch, baseBranch);
            var submodules = await losses.ReadSubmodulesAsync(tab.RepoPath, item.Path);
            try
            {
                if (folderExists)
                {
                    changes = await losses.ReadChangesAsync(item.Path, submodules);
                }
            }
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or DirectoryNotFoundException or System.ComponentModel.Win32Exception)
            {
                (Application.Current as App)?.LogCritical("Delete worktree: read status", exception);
            }

            var losesHead = await operations.ReadLostHeadAsync(tab.RepoPath, item.Path) is not null;
            var result = await ShowTabDialogAsync<DeleteWorktreeDialogResult?>(
                tab,
                new DeleteWorktreeDialog(
                    item.Name,
                    item.Path,
                    changes.Files,
                    branch,
                    branchMerged,
                    baseBranch,
                    item.IsLocked,
                    losesHead ? WorktreeOps.DetachedBackupName(item.Path) : null,
                    folderExists,
                    submodules,
                    submodules.Count == 0 && await losses.HasSubmoduleFoldersAsync(item.Path),
                    await losses.ReadIgnoredExampleAsync(item.Path)));
            if (result is null)
            {
                return;
            }

            // Run the removal on the main repository tab. Closing the deleted worktree's own tab cancels its progress.
            await viewModel.OpenRepositoryAsync(mainPath);
            var commandTab = viewModel.Tabs.FirstOrDefault(candidate => PathsEqual(candidate.RepoPath, mainPath));
            if (commandTab is null)
            {
                return;
            }

            RewriteBackup? backup = null;
            await RunProgressCommandAsync(
                commandTab,
                "Remove worktree",
                (output, token) => RemoveWorktreeAsync(
                    viewModel,
                    commandTab,
                    item,
                    result,
                    queuedToken => losses.ThrowIfChangedAsync(mainPath, item.Path, submodules, changes, queuedToken),
                    kept => backup = kept,
                    output,
                    token),
                closeOnSuccess: true);
            if (backup is not null)
            {
                viewModel.StatusMessage = $"Worktree {item.Name} deleted. Its commits are in Actions > Backups as {backup.Branch}.";
            }
        }, "Remove worktree");
    }

    private static string GetMainRepositoryPath(RepoTabViewModel tab)
    {
        var commonDir = tab.Session.CommonDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(
                Path.GetFileName(commonDir),
                ".git",
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return Path.GetDirectoryName(commonDir) ?? tab.RepoPath;
        }

        return tab.RepoPath;
    }

    private async Task<string?> RemoveWorktreeAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel sourceTab,
        WorktreeItem item,
        DeleteWorktreeDialogResult request,
        Func<CancellationToken, Task> throwIfChanged,
        Action<RewriteBackup?> onBackup,
        Action<string> output,
        CancellationToken token)
    {
        try
        {
            var operations = new WorktreeOps(sourceTab.Session.Runner);
            string mainPath;
            try
            {
                var worktrees = await operations.ListAsync(sourceTab.RepoPath, token);
                mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? sourceTab.RepoPath;
            }
            catch (GitException exception)
            {
                (Application.Current as App)?.LogCritical("Remove worktree: list worktrees", exception);
                mainPath = sourceTab.RepoPath;
            }

            if (viewModel.HasRunningOperationForPath(item.Path))
            {
                return DisabledActionRules.WorktreeTabBusyHint + ".";
            }

            sourceTab.StopWorktreeMonitor(item.Path);
            viewModel.CloseTabsForPath(item.Path);
            try
            {
                await sourceTab.RunMutatingAsync(async queuedToken =>
                {
                    await throwIfChanged(queuedToken);
                    onBackup(await operations.RemoveAsync(mainPath, item.Path, request.Force, output, cancellationToken: queuedToken));
                    if (request.DeleteBranch && !string.IsNullOrWhiteSpace(item.BranchName))
                    {
                        await new BranchOps(sourceTab.Session.Runner).DeleteAsync(mainPath, item.BranchName, force: false, output, cancellationToken: queuedToken);
                    }
                }, token);
            }
            finally
            {
                var remainingTabs = viewModel.Tabs
                    .Where(tab => PathsEqual(tab.Session.CommonDir, sourceTab.Session.CommonDir)
                        && !PathsEqual(tab.RepoPath, item.Path))
                    .ToList();
                foreach (var remaining in remainingTabs)
                {
                    await remaining.FinishCommandAsync();
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or ArgumentException)
        {
            return FormatError(exception);
        }
    }

    private async Task ShowWorktreeDiffAsync(RepoTabViewModel tab, WorktreeItem item)
    {
        var operations = new WorktreeOps(tab.Session.Runner);
        try
        {
            var worktrees = await operations.ListAsync(tab.RepoPath);
            var baseBranch = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Branch;
            if (string.IsNullOrWhiteSpace(baseBranch))
            {
                baseBranch = "HEAD";
            }

            await ShowBranchDiffAsync(
                tab,
                baseBranch,
                item.BranchName,
                "Worktree branch diff",
                "Worktree diff");
        }
        catch (GitException exception)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog("Worktree diff", FormatError(exception)));
        }
    }

    private async Task ShowBranchDiffAsync(
        RepoTabViewModel tab,
        string baseBranch,
        string branchName,
        string title,
        string errorTitle)
    {
        try
        {
            var files = await new WorktreeOps(tab.Session.Runner)
                .ReadBranchDiffAsync(tab.RepoPath, baseBranch, branchName);
            var lines = tab.PreviewDiff(files, "No differences against base.");

            var header = $"{baseBranch}...{branchName} · {(files.Count == 1 ? "1 file" : $"{files.Count} files")}";
            await ShowTabDialogAsync(tab, new DiffPreviewDialog(title, header, lines));
        }
        catch (GitException exception)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog(errorTitle, FormatError(exception)));
        }
    }

    private static bool PathsEqual(string first, string second) => string.Equals(
        NormalizePathForCompare(first),
        NormalizePathForCompare(second),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string NormalizePathForCompare(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private async void OnCreateWorktreeClick(object? sender, RoutedEventArgs e)
    {
        await RunDialogCommandAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await OpenCreateWorktreeDialogAsync(viewModel, tab, null, null);
            }
        }, "Create worktree");
    }

    private async Task OpenCreateWorktreeDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string? selectedCommitSha,
        string? preselectedBranch)
    {
        var operations = new WorktreeOps(tab.Session.Runner);
        string mainPath;
        try
        {
            var worktrees = await operations.ListAsync(tab.RepoPath);
            mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? tab.RepoPath;
        }
        catch (GitException exception)
        {
            (Application.Current as App)?.LogCritical("Create worktree: list worktrees", exception);
            mainPath = tab.RepoPath;
        }

        var branches = await tab.GetLocalBranchNamesAsync();
        var currentBranch = tab.BranchName == "detached HEAD" ? null : tab.BranchName;
        var dialog = new WorktreeCreateDialog(
            mainPath,
            currentBranch,
            branches,
            selectedCommitSha,
            preselectedBranch,
            viewModel.WorktreePathTemplate,
            viewModel.WorktreeInitSubmodules,
            viewModel.WorktreeOpenInVsCode,
            viewModel.EditorCommand);
        var result = await ShowTabDialogAsync<WorktreeCreateDialogResult?>(tab, dialog);
        if (result is null)
        {
            return;
        }

        await CreateWorktreeAsync(viewModel, tab, operations, mainPath, result);
    }

    private async Task CreateWorktreeAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        WorktreeOps operations,
        string mainPath,
        WorktreeCreateDialogResult request)
    {
        var progress = tab.Progress;
        if (Operations.CloseAfterOperations || progress.IsRunning)
        {
            return;
        }

        var worktreePath = WorktreeOps.BuildWorktreePath(mainPath, request.BranchName, viewModel.WorktreePathTemplate);
        var created = false;
        var steps = new List<WorktreeStep>
        {
            new(
                "Updating .git/info/exclude",
                token => operations.EnsureExcludeAsync(tab.Session.CommonDir, token),
                Optional: false),
            new(
                $"Creating worktree at {worktreePath}",
                async token =>
                {
                    await tab.RunMutatingAsync(async queuedToken =>
                    {
                        await operations.AddAsync(
                            tab.RepoPath,
                            request.BranchName,
                            worktreePath,
                            request.BasePoint,
                            request.ExistingBranch,
                            text => progress.Append(text),
                            cancellationToken: queuedToken);
                        created = true;
                    }, token);
                },
                Optional: false),
        };

        if (request.InitializeSubmodules)
        {
            steps.Add(new WorktreeStep(
                "Initializing submodules",
                token => tab.RunMutatingAsync(async queuedToken =>
                {
                    await new SubmoduleOps(tab.Session.Runner)
                        .UpdateAsync(worktreePath, text => progress.Append(text), cancellationToken: queuedToken);
                }, token),
                Optional: true));
        }

        steps.Add(new WorktreeStep(
            "Writing worktree labels",
            async token =>
            {
                var metadata = new WorktreeMetadata
                {
                    Agent = request.Agent,
                    Task = request.Task,
                    CreatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                };
                await tab.RunMutatingAsync(async queuedToken =>
                {
                    await operations.WriteMetadataAsync(worktreePath, metadata, queuedToken);
                    if (!string.IsNullOrEmpty(request.Task))
                    {
                        await operations.SetBranchDescriptionAsync(worktreePath, request.BranchName, request.Task, queuedToken);
                    }
                }, token);
            },
            Optional: true));

        if (request.OpenInVsCode)
        {
            steps.Add(new WorktreeStep(
                PlatformText.OpeningInEditor(viewModel.EditorCommand),
                _ =>
                {
                    _platformShell.OpenInEditor(viewModel.EditorCommand, worktreePath);
                    return Task.CompletedTask;
                },
                Optional: true));
        }

        steps.Add(new WorktreeStep(
            "Opening worktree tab",
            async _ => await viewModel.OpenWorktreeTabAsync(worktreePath),
            Optional: true));

        tab.DialogCommands.ReleaseOwn();
        progress.ShowOutput = viewModel.ShowFullOutput;
        progress.Begin("Creating worktree", request.BranchName, ProgressKind.Local);
        var token = progress.Cancellation.Token;
        var warnings = new List<string>();
        string? error = null;
        string? finalError = null;
        try
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (token.IsCancellationRequested)
                {
                    if (created)
                    {
                        warnings.Add("Cancelled: worktree was created, remaining steps were skipped.");
                    }
                    else
                    {
                        error = "Operation cancelled.";
                    }

                    break;
                }

                progress.SetStep(i + 1, steps.Count, step.Label);
                try
                {
                    await step.Execute(token);
                }
                catch (OperationCanceledException)
                {
                    if (created)
                    {
                        warnings.Add("Cancelled: worktree was created, remaining steps were skipped.");
                    }
                    else
                    {
                        error = "Operation cancelled.";
                    }

                    break;
                }
                catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    var message = FormatError(exception);
                    if (created && step.Optional)
                    {
                        warnings.Add($"{step.Label} failed: {message}");
                        progress.Append($"{message}\n");
                        continue;
                    }

                    error = message;
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical("Create worktree", exception);
            error ??= exception.Message;
        }
        finally
        {
            finalError = error;
            if (finalError is null && warnings.Count > 0)
            {
                finalError = string.Join(Environment.NewLine, warnings);
            }

            progress.Complete(finalError);
            if (string.IsNullOrEmpty(finalError) && !progress.ShowOutput)
            {
                progress.Dismiss();
            }
        }

        if (created && finalError is null)
        {
            viewModel.StatusMessage = $"Worktree created: {worktreePath}";
        }

        // Git can create the branch and then fail to create the worktree.
        await tab.FinishCommandAsync();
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
