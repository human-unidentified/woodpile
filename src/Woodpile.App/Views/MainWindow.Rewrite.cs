using Avalonia;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnHistoryEditsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await OpenHistoryEditsAsync(viewModel, tab);
        }
    }

    private async Task OpenHistoryEditsAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        await RunUiAsync(async () =>
        {
            var backups = await tab.GetRewriteBackupsAsync();
            var action = await ShowTabDialogAsync<RewriteBackupAction?>(tab, new RewriteBackupsDialog(
                backups,
                tab.LocalBranchNames.ToList(),
                await tab.ReadRestoreBlockedReasonAsync(),
                tab.ReadRestoreBlockedReasonAsync));
            if (action is null)
            {
                return;
            }

            if (action.Kind == RewriteBackupActionKind.DeleteOld)
            {
                var items = action.Backups
                    .Select(backup => $"{(backup.Kind == BackupKind.Head ? backup.Branch : $"{RewriteBackupsDialog.KindText(backup)}: {backup.Branch}")}  {backup.ShortSha}  {backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}")
                    .ToList();
                var confirmDeleteOld = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
                    "Delete old backups",
                    action.Backups.Count == 1
                        ? "Delete 1 backup older than 30 days?"
                        : $"Delete {action.Backups.Count} backups older than 30 days?",
                    "Commits that only these backups keep can be lost when git cleans up the repository.",
                    "Delete",
                    dangerous: true,
                    items));
                if (confirmDeleteOld)
                {
                    var refNames = action.Backups.Select(backup => backup.RefName).ToList();
                    await RunProgressCommandAsync(tab, "Delete old backups", (output, token) => tab.DeleteRewriteBackupsAsync(refNames, output, token));
                }

                return;
            }

            var selected = action.Backups[0];
            if (action.Kind == RewriteBackupActionKind.Restore && selected.Kind != BackupKind.Head)
            {
                // Creating a branch or a stash entry loses nothing, so no dialog asks first.
                var isBranch = selected.Kind == BackupKind.Branch;
                var error = await RunProgressCommandAsync(tab, isBranch ? "Restore branch" : "Restore stash", (output, token) =>
                    tab.RestoreRefBackupAsync(selected.RefName, output, token));
                if (error is null)
                {
                    viewModel.StatusMessage = isBranch
                        ? $"Restored branch {selected.Branch}."
                        : $"Restored the stash \"{selected.Branch}\".";
                }
            }
            else if (action.Kind == RewriteBackupActionKind.Restore)
            {
                var scan = await tab.ScanRestoreAsync(selected.RefName, stashLocalChanges: true);
                var dialog = new ConfirmDialog(
                    "Restore backup",
                    $"Reset the current branch and working tree to backup {selected.ShortSha} ({selected.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                    scan.Files.Count > 0 ? IgnoredCollisionsText : null,
                    "Restore",
                    dangerous: true,
                    scan.Files,
                    option: await tab.HasLocalChangesAsync() ? StashBeforeResetOption : null,
                    blockedReason: scan.Refusal,
                    readBlockedReason: stash => tab.ReadRestoreRefusalAsync(selected.RefName, stash));
                if (!await ShowTabDialogAsync<bool>(tab, dialog))
                {
                    return;
                }

                // A clean tree has no check box. Changes that appear after the dialog are stashed.
                var stashLocalChanges = !dialog.HasOption || dialog.IsOptionChecked;
                await ResetToBackupAsync(viewModel, tab, "Restore backup", selected.RefName, stashLocalChanges);
            }
            else
            {
                var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
                    "Delete backup",
                    $"Delete backup {selected.ShortSha} ({selected.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                    null,
                    "Delete",
                    dangerous: true));
                if (confirm)
                {
                    await RunProgressCommandAsync(tab, "Delete backup", (output, token) => tab.DeleteRewriteBackupAsync(selected.RefName, output, token));
                }
            }
        }, "Backups");
    }

    private async Task ShowRewriteUndoAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, string operation)
    {
        if (Operations.CloseAfterOperations || tab.Progress.IsClosing || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return;
        }

        var result = tab.LastRewriteResult;
        if (result is null)
        {
            return;
        }

        if (result.HasConflicts)
        {
            if (!tab.HasOperationBanner)
            {
                return;
            }

            await ShowTabDialogAsync(tab, new ErrorDialog(
                "History rewrite conflict",
                "The rebase stopped with conflicts. Resolve them and press Continue or Abort in the banner."));
            return;
        }

        var undo = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
            operation,
            $"{operation} completed. Undo the rewrite and return to {result.Backup.ShortSha}?",
            null,
            "Undo",
            dangerous: false,
            blockedReason: await tab.ReadRestoreBlockedReasonAsync(),
            readBlockedReason: _ => tab.ReadRestoreBlockedReasonAsync()));
        if (!undo)
        {
            viewModel.StatusMessage = $"{operation} completed. Backup: {result.Backup.RefName}";
            return;
        }

        var stashLocalChanges = true;
        try
        {
            var head = await tab.Session.ReadHeadAsync();
            var dirty = await tab.HasLocalChangesAsync();
            var changed = dirty || !string.Equals(head.Sha, result.HeadSha, StringComparison.OrdinalIgnoreCase);
            var scan = await tab.ScanRestoreAsync(result.Backup.RefName, stashLocalChanges: true);
            if (changed || scan.Files.Count > 0 || scan.Refusal is not null)
            {
                var resetText = changed ? "Reset hard to the backup? New commits stay in a new backup." : null;
                var ignoredText = scan.Files.Count > 0 ? IgnoredCollisionsText : null;
                var dialog = new ConfirmDialog(
                    "Undo history edit",
                    changed ? "There are new commits or changes since the rewrite." : $"Reset hard to {result.Backup.ShortSha}?",
                    string.Join(" ", new[] { resetText, ignoredText }.OfType<string>()),
                    "Undo",
                    dangerous: true,
                    scan.Files,
                    option: dirty ? StashBeforeResetOption : null,
                    blockedReason: scan.Refusal,
                    readBlockedReason: stash => tab.ReadRestoreRefusalAsync(result.Backup.RefName, stash));
                if (!await ShowTabDialogAsync<bool>(tab, dialog))
                {
                    return;
                }

                stashLocalChanges = !dialog.HasOption || dialog.IsOptionChecked;
            }
        }
        catch (GitException exception)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog("Undo history edit", FormatError(exception)));
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            (Application.Current as App)?.LogCritical("Undo history edit", exception);
            await ShowTabDialogAsync(tab, new ErrorDialog("Undo history edit", FormatError(exception)));
            return;
        }

        await ResetToBackupAsync(viewModel, tab, "Undo history edit", result.Backup.RefName, stashLocalChanges);
    }

    private const string IgnoredCollisionsText =
        "The reset replaces these ignored files. Woodpile always puts them into a stash first.";

    private static ConfirmOption StashBeforeResetOption { get; } = new(
        "Stash local changes first",
        "Puts your uncommitted changes and untracked files into a stash before the reset (git stash push --include-untracked).",
        "Uncommitted changes will be lost.");

    private async Task ResetToBackupAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string title,
        string backupRef,
        bool stashLocalChanges)
    {
        string? stash = null;
        var error = await RunProgressCommandAsync(tab, title, (output, token) =>
            tab.UndoRewriteAsync(backupRef, stashLocalChanges, name => stash = name, output, token));
        if (stash is not null)
        {
            var content = stashLocalChanges ? "Your local changes are" : "The replaced files are";
            viewModel.StatusMessage = error is null
                ? $"{content} in the stash \"{stash}\"."
                : $"{title} failed. Your changes are in the stash \"{stash}\".";
        }
    }

    private static string GetWoodpileExecutablePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath)
            && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var fileName = OperatingSystem.IsWindows() ? "Woodpile.exe" : "Woodpile";
        return Path.Combine(AppContext.BaseDirectory, fileName);
    }

    private async Task<RewriteEligibility?> EnsureRewriteReadyAsync(RepoTabViewModel tab, HistoryRow commit)
    {
        await tab.ShowCurrentStatusAsync();
        if (tab.HasOperationBanner)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog(
                "Rewrite history",
                DisabledActionRules.RewriteBlockedReason(true)!));
            return null;
        }

        var eligibility = await tab.CheckRewriteEligibilityAsync(commit);
        if (!eligibility.CanRewrite)
        {
            await ShowTabDialogAsync(tab, new ErrorDialog(
                "Rewrite history",
                eligibility.Reason ?? "This commit cannot be rewritten."));
            return null;
        }

        return eligibility;
    }

    private async void OnRewordCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await RewordCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task RewordCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            if (await EnsureRewriteReadyAsync(tab, commit) is null)
            {
                return;
            }

            RewordCheck check;
            try
            {
                check = await tab.ReadRewordCheckAsync(commit.Sha);
            }
            catch (GitException exception)
            {
                await ShowTabDialogAsync(tab, new ErrorDialog("Reword commit", FormatError(exception)));
                return;
            }

            var result = await ShowTabDialogAsync<string?>(tab, new CommitMessageDialog(
                "Reword commit",
                check.Message.Text,
                viewModel.CommitGuideColumn,
                viewModel.ShowCommitGuide,
                viewModel.DiffTypefaceValue.FontFamily,
                viewModel.DiffFontSelection.Size,
                check.BlockedReason));
            if (result is null || CommitMessageRules.IsUnchanged(check.Message, result))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(result))
            {
                await ShowTabDialogAsync(tab, new ErrorDialog("Reword commit", "Commit message is required."));
                return;
            }

            var error = await RunProgressCommandAsync(
                tab,
                "Reword commit",
                (output, token) => tab.RewordCommitAsync(commit.Sha, result.TrimEnd(), GetWoodpileExecutablePath(), output, token),
                kind: ProgressKind.Rewrite);
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Reword commit");
            }
        }, "Reword commit");
    }

    private async void OnFixupCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await FixupCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task FixupCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            var eligibility = await EnsureRewriteReadyAsync(tab, commit);
            if (eligibility is null)
            {
                return;
            }

            if (eligibility.IsRoot)
            {
                await ShowTabDialogAsync(tab, new ErrorDialog("Fixup with previous", DisabledActionRules.FixupRootCommitHint));
                return;
            }

            if (await tab.ReadHistoryEditBlockAsync(commit.Sha, "fixup") is { } reason)
            {
                viewModel.StatusMessage = reason;
                return;
            }

            var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
                "Fixup with previous",
                $"Squash commit {commit.ShortSha} '{commit.Subject}' into its previous commit?",
                "The previous commit message is kept.",
                "Fixup",
                dangerous: false));
            if (!confirm)
            {
                return;
            }

            var error = await RunProgressCommandAsync(
                tab,
                "Fixup commit",
                (output, token) => tab.FixupCommitAsync(commit.Sha, GetWoodpileExecutablePath(), output, token),
                kind: ProgressKind.Rewrite);
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Fixup commit");
            }
        }, "Fixup commit");
    }

    private async void OnDropCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await DropCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task DropCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            if (await EnsureRewriteReadyAsync(tab, commit) is null)
            {
                return;
            }

            if (await tab.ReadHistoryEditBlockAsync(commit.Sha, "drop") is { } reason)
            {
                viewModel.StatusMessage = reason;
                return;
            }

            var files = !tab.IsCommitFilesStale
                    && tab.CommitFiles.Count > 0
                    && string.Equals(tab.SelectedCommit?.Sha, commit.Sha, StringComparison.OrdinalIgnoreCase)
                ? tab.CommitFiles.Select(file => file.Path).ToList()
                : (await tab.Session.ReadCommitFileChangesAsync(commit.Sha)).Select(change => change.Path).ToList();
            var confirm = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
                "Drop commit",
                $"Drop commit {commit.ShortSha} '{commit.Subject}'?",
                files.Count == 0 ? "This commit has no file changes." : "Files changed by this commit:",
                "Drop commit",
                dangerous: true,
                files.Count == 0 ? null : files));
            if (!confirm)
            {
                return;
            }

            var error = await RunProgressCommandAsync(
                tab,
                "Drop commit",
                (output, token) => tab.DropCommitAsync(commit.Sha, GetWoodpileExecutablePath(), output, token),
                kind: ProgressKind.Rewrite);
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Drop commit");
            }
        }, "Drop commit");
    }
}
