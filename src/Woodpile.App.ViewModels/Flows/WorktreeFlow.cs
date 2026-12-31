using System.Globalization;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The worktree commands of the sidebar and the menus, and the branch diff window.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class WorktreeFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    IPlatformShell platformShell,
    Action<string, Exception> logCritical)
{
    public async Task CreateAsync(RepoTabViewModel tab, string? selectedCommitSha = null, string? preselectedBranch = null)
    {
        var worktreeOps = new WorktreeOps(tab.Session.Runner);
        string mainPath;
        try
        {
            var worktrees = await worktreeOps.ListAsync(tab.RepoPath);
            mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? tab.RepoPath;
        }
        catch (GitException exception)
        {
            logCritical("Create worktree: list worktrees", exception);
            mainPath = tab.RepoPath;
        }

        var branches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var request = new WorktreeCreateDialogRequest(
            mainPath,
            tab.Head.Branch,
            branches,
            selectedCommitSha,
            preselectedBranch,
            main.WorktreePathTemplate,
            main.WorktreeInitSubmodules,
            main.WorktreeOpenInVsCode,
            main.EditorCommand,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token));
        main.BeginDialog(tab);
        var result = await dialogs.ShowWorktreeCreateAsync(request);
        if (result is null)
        {
            return;
        }

        await CreateAsync(tab, worktreeOps, mainPath, result);
    }

    public async Task EditLabelsAsync(RepoTabViewModel tab, WorktreeItem item)
    {
        var worktreeOps = new WorktreeOps(tab.Session.Runner);
        var current = await worktreeOps.ReadMetadataAsync(item.Path);
        main.BeginDialog(tab);
        var result = await dialogs.ShowWorktreeLabelsAsync(new WorktreeLabelsDialogRequest(current));
        if (result is null)
        {
            return;
        }

        try
        {
            await tab.RunAndFinishAsync(async token =>
            {
                var saved = await worktreeOps.UpdateMetadataAsync(item.Path, current, result, token);
                if (!string.IsNullOrEmpty(item.BranchName) && result.Task != current.Task.Trim())
                {
                    await worktreeOps.SetBranchDescriptionAsync(item.Path, item.BranchName, saved.Task, token);
                }

                main.StatusMessage = $"Worktree labels updated: {item.Name}";
            }, CancellationToken.None);
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!ReferenceEquals(main.ActiveTab, tab))
            {
                // The status bar belongs to the active tab. Keep the error for this tab, like a refresh error.
                main.KeepStatusMessage(tab, $"Could not save the labels of {item.Name}. {UiErrors.Format(exception)}");
                return;
            }

            await ShowErrorAsync(tab, "Worktree labels", exception);
        }
    }

    public async Task DeleteAsync(RepoTabViewModel tab, WorktreeItem item)
    {
        var worktreeOps = new WorktreeOps(tab.Session.Runner);
        var losses = new WorktreeLossReader(tab.Session.Runner);
        var folderExists = Directory.Exists(item.Path);
        var changes = (All: folderExists ? item.ChangesCount : 0, Files: folderExists ? item.ChangesCount : 0);
        var gitLink = Path.Combine(item.Path, ".git");
        if (folderExists && !File.Exists(gitLink))
        {
            var reason = Directory.Exists(gitLink) ? "holds another git repository" : "has no .git file";
            await ShowErrorAsync(tab, "Delete worktree", new InvalidOperationException(
                $"Nothing was deleted. The folder '{item.Path}' {reason}, so it is not this worktree. Move the folder away, then delete the worktree again."));
            return;
        }

        string? baseBranch = null;
        string? mainPath = null;
        try
        {
            var worktrees = await worktreeOps.ListAsync(tab.RepoPath);
            var mainWorktree = worktrees.FirstOrDefault(worktree => worktree.IsMain);
            baseBranch = mainWorktree?.Branch;
            mainPath = mainWorktree?.Path;
        }
        catch (GitException exception)
        {
            logCritical("Delete worktree: list worktrees", exception);
        }

        if (string.IsNullOrWhiteSpace(baseBranch))
        {
            baseBranch = "HEAD";
        }

        mainPath = string.IsNullOrWhiteSpace(mainPath) ? GetMainRepositoryPath(tab) : mainPath;

        var branch = string.IsNullOrWhiteSpace(item.BranchName) ? null : item.BranchName;
        var branchMerged = branch is not null
            && await worktreeOps.IsBranchMergedAsync(tab.RepoPath, branch, baseBranch);
        IReadOnlyList<WorktreeSubmodule> submodules;
        IReadOnlyList<string> gitlinks;
        try
        {
            submodules = await losses.ReadSubmodulesAsync(tab.RepoPath, item.Path);
            gitlinks = await losses.ReadGitlinkSnapshotAsync(item.Path, submodules);
        }
        catch (InvalidOperationException exception)
        {
            await ShowErrorAsync(tab, "Delete worktree", exception);
            return;
        }
        try
        {
            if (folderExists)
            {
                changes = await losses.ReadChangesAsync(item.Path, submodules);
            }
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or DirectoryNotFoundException or System.ComponentModel.Win32Exception)
        {
            logCritical("Delete worktree: read status", exception);
        }

        var losesHead = await worktreeOps.ReadLostHeadAsync(tab.RepoPath, item.Path) is not null;
        var request = new DeleteWorktreeDialogRequest(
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
            await losses.ReadIgnoredExampleAsync(item.Path));
        main.BeginDialog(tab);
        var result = await dialogs.ShowDeleteWorktreeAsync(request);
        if (result is null)
        {
            return;
        }

        // Run the removal on the main repository tab. Closing the deleted worktree's own tab cancels its progress.
        await main.OpenRepositoryAsync(mainPath);
        var commandTab = main.Tabs.FirstOrDefault(candidate => PathText.Same(candidate.RepoPath, mainPath));
        if (commandTab is null)
        {
            return;
        }

        RewriteBackup? backup = null;
        await operations.RunAsync(
            commandTab,
            ProgressTitle.For("Remove worktree"),
            (output, token) => RemoveAsync(
                commandTab,
                item,
                result,
                queuedToken => !folderExists && Directory.Exists(item.Path)
                    // The question showed none of its files.
                    ? throw new InvalidOperationException(
                        "Nothing was deleted. The folder of this worktree is back. Delete the worktree again to see what is in it.")
                    : losses.ThrowIfChangedAsync(mainPath, item.Path, submodules, changes, gitlinks, queuedToken),
                kept => backup = kept,
                output,
                token),
            closeOnSuccess: true);
        if (backup is not null)
        {
            main.StatusMessage = $"Worktree {item.Name} deleted. Its commits are in Actions > Backups as {backup.Branch}.";
        }
    }

    /// <summary>Asks only when a missing worktree has commits or stashes that are nowhere else.</summary>
    public async Task PruneAsync(RepoTabViewModel tab)
    {
        var worktreeOps = new WorktreeOps(tab.Session.Runner);
        var losses = new WorktreeLossReader(tab.Session.Runner);
        IReadOnlyList<RewriteBackup> backups = [];
        await operations.RunAfterCheckAsync(
            tab,
            ProgressTitle.For("Prune worktrees"),
            async token => CreatePruneQuestion(
                await worktreeOps.ReadLostPruneHeadsAsync(tab.RepoPath, token),
                await losses.ReadLostPruneSubmodulesAsync(tab.RepoPath, token)),
            "Nothing was pruned. The missing worktrees changed, and there is more to lose now. Prune again to see it.",
            async (output, token) => backups = await worktreeOps.PruneAsync(tab.RepoPath, output, token));
        if (backups.Count > 0)
        {
            main.StatusMessage = $"Missing worktrees pruned. Their commits are in Actions > Backups as {string.Join(", ", backups.Select(backup => backup.Branch))}.";
        }
    }

    private static ConfirmRequest? CreatePruneQuestion(IReadOnlyList<WorktreeInfo> heads, IReadOnlyList<WorktreeSubmodule> submodules)
    {
        if (heads.Count + submodules.Count == 0)
        {
            return null;
        }

        var details = new List<string>();
        if (heads.Count > 0)
        {
            details.Add((heads.Count == 1
                ? "1 missing worktree is on a detached HEAD, and no branch or tag has its last commits."
                : $"{heads.Count} missing worktrees are on a detached HEAD, and no branch or tag has their last commits.")
                + " Woodpile keeps them in Actions > Backups.");
        }

        if (submodules.Count > 0)
        {
            details.Add(submodules.Count == 1
                ? "1 submodule of a missing worktree is deleted with its git folder. Its commits on no remote branch and its stashes will be lost."
                : $"{submodules.Count} submodules of missing worktrees are deleted with their git folders. Their commits on no remote branch and their stashes will be lost.");
        }

        return new ConfirmRequest(
            "Prune missing worktrees",
            "Prune missing worktrees?",
            string.Join("\n\n", details),
            "Prune",
            Dangerous: true,
            // The dialog cuts a long list, so the items that are lost for good come first.
            [.. submodules.Select(FormatLostSubmodule), .. heads.Select(head => $"{head.Path} ({ShaText.ShortSha(head.HeadSha)})")]);
    }

    private static string FormatLostSubmodule(WorktreeSubmodule submodule)
    {
        var commits = submodule.CommitsOnNoRemoteBranch switch
        {
            null => "unknown commits",
            1 => "1 commit",
            var count => $"{count} commits",
        };
        var stashes = submodule.Stashes switch
        {
            0 => string.Empty,
            1 => ", 1 stash",
            var count => $", {count} stashes",
        };
        return $"{submodule.Path} ({commits}{stashes})";
    }

    public async Task ShowDiffAgainstBaseAsync(RepoTabViewModel tab, WorktreeItem item)
    {
        var worktreeOps = new WorktreeOps(tab.Session.Runner);
        try
        {
            var worktrees = await worktreeOps.ListAsync(tab.RepoPath);
            var baseBranch = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Branch;
            if (string.IsNullOrWhiteSpace(baseBranch))
            {
                baseBranch = "HEAD";
            }

            await ShowBranchDiffAsync(tab, baseBranch, item.BranchName, "Worktree branch diff", "Worktree diff");
        }
        catch (GitException exception)
        {
            await ShowErrorAsync(tab, "Worktree diff", exception);
        }
    }

    public async Task ShowBranchDiffAsync(
        RepoTabViewModel tab,
        string baseBranch,
        string branchName,
        string title,
        string errorTitle)
    {
        try
        {
            IReadOnlyList<DiffFile> files = [];
            async Task<IReadOnlyList<DiffFile>> ReadAsync(DiffWhitespace whitespace, int? maxFileBytes, CancellationToken token)
            {
                var read = await new WorktreeOps(tab.Session.Runner)
                    .ReadBranchDiffAsync(tab.RepoPath, baseBranch, branchName, maxFileBytes, whitespace, token);
                // Only the exact diff names all the files, for the count in the header.
                if (whitespace == DiffWhitespace.Exact)
                {
                    files = read;
                }

                return read;
            }

            using var diff = new DiffPreviewViewModel(main.Diff, tab, ReadAsync, "No differences against base.");
            await diff.LoadAsync();
            var count = files.Count == 1 ? "1 file" : $"{files.Count} files";
            // The read stops at a file that is too large, so more files can follow it.
            var atLeast = files.Any(file => file.IsTooLarge) ? "at least " : string.Empty;
            var header = $"{baseBranch}...{branchName} · {atLeast}{count}";
            main.BeginDialog(tab);
            await dialogs.ShowDiffWindowAsync(new DiffWindowDialogRequest(title, header, diff));
        }
        catch (GitException exception)
        {
            await ShowErrorAsync(tab, errorTitle, exception);
        }
    }

    private async Task CreateAsync(
        RepoTabViewModel tab,
        WorktreeOps worktreeOps,
        string mainPath,
        WorktreeCreateDialogResult request)
    {
        var progress = tab.Progress;
        if (operations.CloseAfterOperations || progress.IsRunning)
        {
            return;
        }

        var worktreePath = WorktreeOps.BuildWorktreePath(mainPath, request.BranchName, main.WorktreePathTemplate);
        var created = false;
        var steps = new List<OperationStep>
        {
            new(
                "Updating .git/info/exclude",
                token => worktreeOps.EnsureExcludeAsync(tab.Session.CommonDir, token),
                Optional: false),
            new(
                $"Creating worktree at {worktreePath}",
                async token =>
                {
                    await tab.RunMutatingAsync(async queuedToken =>
                    {
                        await worktreeOps.AddAsync(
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
            steps.Add(new OperationStep(
                "Initializing submodules",
                token => tab.RunMutatingAsync(async queuedToken =>
                {
                    await new SubmoduleOps(tab.Session.Runner)
                        .UpdateAsync(worktreePath, text => progress.Append(text), cancellationToken: queuedToken);
                }, token),
                Optional: true));
        }

        steps.Add(new OperationStep(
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
                    await worktreeOps.WriteMetadataAsync(worktreePath, metadata, queuedToken);
                    if (!string.IsNullOrEmpty(request.Task))
                    {
                        await worktreeOps.SetBranchDescriptionAsync(worktreePath, request.BranchName, request.Task, queuedToken);
                    }
                }, token);
            },
            Optional: true));

        if (request.OpenInVsCode)
        {
            steps.Add(new OperationStep(
                PlatformText.OpeningInEditor(main.EditorCommand),
                _ =>
                {
                    platformShell.OpenInEditor(main.EditorCommand, worktreePath);
                    return Task.CompletedTask;
                },
                Optional: true));
        }

        steps.Add(new OperationStep(
            "Opening worktree tab",
            async _ => await main.OpenWorktreeTabAsync(worktreePath),
            Optional: true));

        var error = await operations.RunStepsAsync(
            tab,
            "Creating worktree",
            request.BranchName,
            steps,
            () => created,
            "Cancelled: worktree was created, remaining steps were skipped.");
        if (created && error is null)
        {
            main.StatusMessage = $"Worktree created: {worktreePath}";
        }

        // Git can create the branch and then fail to create the worktree.
        await tab.FinishCommandAsync();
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

    private async Task<string?> RemoveAsync(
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
            var worktreeOps = new WorktreeOps(sourceTab.Session.Runner);
            string mainPath;
            try
            {
                var worktrees = await worktreeOps.ListAsync(sourceTab.RepoPath, token);
                mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? sourceTab.RepoPath;
            }
            catch (GitException exception)
            {
                logCritical("Remove worktree: list worktrees", exception);
                mainPath = sourceTab.RepoPath;
            }

            if (main.HasRunningOperationForPath(item.Path))
            {
                return DisabledActionRules.WorktreeTabBusyHint + ".";
            }

            sourceTab.WorktreeList.StopWorktreeMonitor(item.Path);
            main.CloseTabsForPath(item.Path);
            try
            {
                await sourceTab.RunMutatingAsync(async queuedToken =>
                {
                    onBackup(await worktreeOps.RemoveAsync(mainPath, item.Path, request.Force, output,
                        beforeRemove: throwIfChanged,
                        cancellationToken: queuedToken));
                    if (request.DeleteBranch && !string.IsNullOrWhiteSpace(item.BranchName))
                    {
                        await new BranchOps(sourceTab.Session.Runner).DeleteAsync(mainPath, item.BranchName, force: false, output, cancellationToken: queuedToken);
                    }
                }, token);
            }
            finally
            {
                var remainingTabs = main.Tabs
                    .Where(tab => PathText.Same(tab.Session.CommonDir, sourceTab.Session.CommonDir)
                        && !PathText.Same(tab.RepoPath, item.Path))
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
            return UiErrors.Format(exception);
        }
    }

    private Task ShowErrorAsync(RepoTabViewModel tab, string title, Exception exception)
    {
        main.BeginDialog(tab);
        return dialogs.ShowErrorAsync(title, UiErrors.Format(exception));
    }
}
