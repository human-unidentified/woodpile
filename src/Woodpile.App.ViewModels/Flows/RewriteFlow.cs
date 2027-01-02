using System.Globalization;
using System.Text.RegularExpressions;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>History edits of one commit and the backup restore actions.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed partial class RewriteFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    Action<string, Exception> logCritical,
    Func<string>? executablePath = null)
{
    private const string CollisionsText =
        "The reset replaces these files that are not in git. Woodpile always puts them into a stash first.";

    private static ConfirmOption StashBeforeResetOption { get; } = new(
        "Stash local changes first",
        "Puts your uncommitted changes and untracked files into a stash before the reset (git stash push --include-untracked).",
        "Uncommitted changes will be lost.");

    private readonly Func<string> _executablePath = executablePath ?? GetWoodpileExecutablePath;

    public async Task OpenBackupsAsync(RepoTabViewModel tab)
    {
        var backups = await tab.GetRewriteBackupsAsync();
        var localBranches = tab.LocalBranchNames.ToList();
        var request = new RewriteBackupsDialogRequest(
            backups,
            localBranches,
            await tab.ReadRestoreBlockedReasonAsync(),
            tab.ReadRestoreBlockedReasonAsync);
        main.BeginDialog(tab);
        if (await dialogs.ShowRewriteBackupsAsync(request) is { } action)
        {
            await RunBackupActionAsync(tab, action);
        }
    }

    /// <summary>Asks when the action can lose something, then runs it.</summary>
    public async Task RunBackupActionAsync(RepoTabViewModel tab, RewriteBackupsDialogResult action)
    {
        if (action.Kind == RewriteBackupActionKind.DeleteOld)
        {
            var items = action.Backups
                .Select(backup => $"{(backup.Kind == BackupKind.Head ? backup.Branch : $"{RewriteBackupText.KindText(backup)}: {backup.Branch}")}  {backup.ShortSha}  {backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}")
                .ToList();
            main.BeginDialog(tab);
            var confirmDeleteOld = await dialogs.ConfirmAsync(new ConfirmRequest(
                "Delete old backups",
                action.Backups.Count == 1
                    ? "Delete 1 backup older than 30 days?"
                    : $"Delete {action.Backups.Count} backups older than 30 days?",
                "Commits that only these backups keep can be lost when git cleans up the repository.",
                "Delete",
                Dangerous: true,
                items));
            if (confirmDeleteOld)
            {
                var refNames = action.Backups.Select(backup => backup.RefName).ToList();
                await operations.RunAsync(tab, ProgressTitle.For("Delete old backups"), (output, token) =>
                    tab.DeleteRewriteBackupsAsync(refNames, output, token));
            }

            return;
        }

        var selected = action.Backups[0];
        if (action.Kind == RewriteBackupActionKind.Restore && selected.Kind == BackupKind.Discard)
        {
            await RestoreDiscardBackupAsync(tab, selected);
        }
        else if (action.Kind == RewriteBackupActionKind.Restore && selected.Kind != BackupKind.Head)
        {
            // Creating a branch or a stash entry loses nothing, so no dialog asks first.
            var isBranch = selected.Kind == BackupKind.Branch;
            var error = await operations.RunAsync(tab, ProgressTitle.For(isBranch ? "Restore branch" : "Restore stash"), (output, token) =>
                tab.RestoreRefBackupAsync(selected.RefName, output, token));
            if (error is null)
            {
                main.StatusMessage = isBranch
                    ? $"Restored branch {selected.Branch}."
                    : $"Restored the stash \"{selected.Branch}\".";
            }
        }
        else if (action.Kind == RewriteBackupActionKind.Restore)
        {
            var scan = await tab.ScanRestoreAsync(selected.RefName, stashLocalChanges: true);
            var hasLocalChanges = await tab.HasLocalChangesAsync();
            main.BeginDialog(tab);
            var dialog = await dialogs.ConfirmOptionAsync(new ConfirmOptionRequest(
                "Restore backup",
                $"Reset the current branch and working tree to backup {selected.ShortSha} ({selected.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                scan.Files.Count > 0 ? CollisionsText : null,
                "Restore",
                Dangerous: true,
                scan.Files,
                Option: hasLocalChanges ? StashBeforeResetOption : null,
                BlockedReason: scan.Refusal,
                ReadBlockedReason: stash => tab.ReadRestoreRefusalAsync(selected.RefName, stash)));
            if (!dialog.Confirmed)
            {
                return;
            }

            // A clean tree has no check box. Changes that appear after the dialog are stashed.
            await ResetToBackupAsync(tab, "Restore backup", "Restore", selected.RefName, dialog.OptionChecked);
        }
        else
        {
            main.BeginDialog(tab);
            var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
                "Delete backup",
                $"Delete backup {selected.ShortSha} ({selected.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                null,
                "Delete",
                Dangerous: true));
            if (confirm)
            {
                await operations.RunAsync(tab, ProgressTitle.For("Delete backup"), (_, token) =>
                    tab.DeleteRewriteBackupAsync(selected.RefName, token));
            }
        }
    }

    private async Task RestoreDiscardBackupAsync(RepoTabViewModel tab, RewriteBackup backup)
    {
        IReadOnlyList<string> files;
        try
        {
            files = await new RewriteOps(tab.Session.Runner).ReadDiscardBackupFilesAsync(tab.RepoPath, backup.RefName);
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Restore backup", UiErrors.Format(exception));
            return;
        }

        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Restore backup",
            $"Restore {files.Count} {(files.Count == 1 ? "file" : "files")} from backup {backup.ShortSha} ({backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
            "The current edits in these files are replaced. Woodpile keeps a backup of their current content in Actions > Backups.",
            "Restore",
            Dangerous: true,
            files));
        if (!confirm)
        {
            return;
        }

        var restored = 0;
        var error = await operations.RunAsync(tab, ProgressTitle.For("Restore backup"), (_, token) =>
            tab.ExecuteAndRefreshAsync(async commandToken =>
            {
                restored = await new RewriteOps(tab.Session.Runner)
                    .RestoreDiscardBackupAsync(tab.RepoPath, backup.RefName, commandToken);
            }, token));
        if (error is null)
        {
            main.StatusMessage = $"Restored {restored} {(restored == 1 ? "file" : "files")} from backup {backup.ShortSha}.";
        }
    }

    public async Task RewordAsync(RepoTabViewModel tab, HistoryRow commit)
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
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Reword commit", UiErrors.Format(exception));
            return;
        }

        main.BeginDialog(tab);
        var result = await dialogs.ShowCommitMessageAsync(new CommitMessageDialogRequest(
            "Reword commit",
            check.Message.Text,
            main.CommitGuideColumn,
            main.ShowCommitGuide,
            main.Diff.Font,
            check.BlockedReason));
        if (result is null || CommitMessageRules.IsUnchanged(check.Message, result))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(result))
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Reword commit", "Commit message is required.");
            return;
        }

        var error = await operations.RunAsync(
            tab,
            ProgressTitle.For("Reword commit"),
            (output, token) => tab.RewordCommitAsync(commit.Sha, result.TrimEnd(), _executablePath(), output, token),
            kind: ProgressKind.Rewrite);
        if (string.IsNullOrEmpty(error))
        {
            await ShowRewriteUndoAsync(tab, "Reword commit");
        }
    }

    public async Task FixupAsync(RepoTabViewModel tab, HistoryRow commit)
    {
        var eligibility = await EnsureRewriteReadyAsync(tab, commit);
        if (eligibility is null)
        {
            return;
        }

        if (eligibility.IsRoot)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Fixup with previous", DisabledActionRules.FixupRootCommitHint);
            return;
        }

        if (await tab.ReadHistoryEditBlockAsync(commit.Sha, RewriteAction.Fixup) is { } reason)
        {
            main.StatusMessage = reason;
            return;
        }

        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Fixup with previous",
            $"Squash commit {commit.ShortSha} '{commit.Subject}' into its previous commit?",
            "The previous commit message is kept.",
            "Fixup",
            Dangerous: false));
        if (!confirm)
        {
            return;
        }

        var error = await operations.RunAsync(
            tab,
            ProgressTitle.For("Fixup commit"),
            (output, token) => tab.FixupCommitAsync(commit.Sha, _executablePath(), output, token),
            kind: ProgressKind.Rewrite);
        if (string.IsNullOrEmpty(error))
        {
            await ShowRewriteUndoAsync(tab, "Fixup commit");
        }
    }

    public async Task DropAsync(RepoTabViewModel tab, HistoryRow commit)
    {
        if (await EnsureRewriteReadyAsync(tab, commit) is null)
        {
            return;
        }

        if (await tab.ReadHistoryEditBlockAsync(commit.Sha, RewriteAction.Drop) is { } reason)
        {
            main.StatusMessage = reason;
            return;
        }

        var files = !tab.CommitDetails.IsCommitFilesStale
                && tab.CommitDetails.CommitFiles.Count > 0
                && string.Equals(tab.CommitDetails.SelectedCommit?.Sha, commit.Sha, StringComparison.OrdinalIgnoreCase)
            ? tab.CommitDetails.CommitFiles.Select(file => file.Path).ToList()
            : (await tab.Session.ReadCommitFileChangesAsync(commit.Sha)).Select(change => change.Path).ToList();
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Drop commit",
            $"Drop commit {commit.ShortSha} '{commit.Subject}'?",
            files.Count == 0 ? "This commit has no file changes." : "Files changed by this commit:",
            "Drop commit",
            Dangerous: true,
            files.Count == 0 ? null : files));
        if (!confirm)
        {
            return;
        }

        var error = await operations.RunAsync(
            tab,
            ProgressTitle.For("Drop commit"),
            (output, token) => tab.DropCommitAsync(commit.Sha, _executablePath(), output, token),
            kind: ProgressKind.Rewrite);
        if (string.IsNullOrEmpty(error))
        {
            await ShowRewriteUndoAsync(tab, "Drop commit");
        }
    }

    /// <param name="oldest">The commit at the bottom of the list, or null for the commits that no remote has.</param>
    public async Task RebaseInteractivelyAsync(RepoTabViewModel tab, HistoryRow? oldest)
    {
        const string title = "Interactive rebase";
        await tab.RefreshStatusAsync();
        if (DisabledActionRules.RewriteBlockedReason(tab.HasOperationBanner) is { } blocked)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync(title, blocked);
            return;
        }

        RebaseRange range;
        try
        {
            var reader = new RebaseRangeReader(tab.Session.Runner);
            range = oldest is null
                ? await reader.ReadDefaultAsync(tab.RepoPath)
                : await reader.ReadDownToAsync(tab.RepoPath, oldest.Sha);
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync(title, UiErrors.Format(exception));
            return;
        }

        RebasePlan? plan;
        using (var viewModel = main.CreateInteractiveRebaseViewModel(tab, range))
        {
            main.BeginDialog(tab);
            plan = await dialogs.ShowInteractiveRebaseAsync(new InteractiveRebaseDialogRequest(viewModel));
        }

        if (plan is null)
        {
            return;
        }

        var hasPublished = range.Commits.SkipLast(RebaseTodoWriter.CountUntouched(plan, range.Commits)).Any(commit => commit.IsPublished);
        var error = await operations.RunAsync(
            tab,
            new ProgressTitle("Rebasing", "Rebase failed"),
            (output, token) => tab.ExecuteRewriteOperationAsync(
                queuedToken => new RebasePlanOps(tab.Session.Runner)
                    .RunAsync(tab.RepoPath, plan, _executablePath(), ShowSteps(tab, output), queuedToken),
                token),
            kind: ProgressKind.Rewrite);
        if (hasPublished && tab.LastRewriteResult is { } rewritten)
        {
            main.PushedRebases.Add(tab, rewritten.Backup);
        }

        if (!string.IsNullOrEmpty(error))
        {
            return;
        }

        if (tab.LastRewriteResult is { HasConflicts: false } result)
        {
            await tab.SelectCommitByShaAsync(result.HeadSha);
        }

        var commits = $"Rebased {plan.Steps.Count} commits.";
        await ShowRewriteUndoAsync(tab, title, hasPublished ? $"{commits} Force push needed." : commits);
    }

    private static Action<string> ShowSteps(RepoTabViewModel tab, Action<string> output) => text =>
    {
        output(text);
        if (RebaseStepRegex().Matches(text) is { Count: > 0 } steps)
        {
            tab.Progress.ShowStep(
                int.Parse(steps[^1].Groups[1].ValueSpan, CultureInfo.InvariantCulture),
                int.Parse(steps[^1].Groups[2].ValueSpan, CultureInfo.InvariantCulture),
                "Rebasing");
        }
    };

    [GeneratedRegex(@"Rebasing \((\d{1,6})/(\d{1,6})\)")]
    private static partial Regex RebaseStepRegex();

    /// <param name="summary">What the edit did, for the question and the status bar.</param>
    private async Task ShowRewriteUndoAsync(RepoTabViewModel tab, string operation, string? summary = null)
    {
        summary ??= $"{operation} completed.";
        if (operations.CloseAfterOperations || tab.Progress.IsClosing || !ReferenceEquals(main.ActiveTab, tab))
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

            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync(
                "History rewrite conflict",
                "The rebase stopped with conflicts. Resolve them and press Continue or Abort in the banner.");
            return;
        }

        var blockedReason = await tab.ReadRestoreBlockedReasonAsync();
        main.BeginDialog(tab);
        var undo = await dialogs.ConfirmOptionAsync(new ConfirmOptionRequest(
            operation,
            $"{summary} Undo the rewrite and return to {result.Backup.ShortSha}?",
            null,
            "Undo",
            Dangerous: false,
            BlockedReason: blockedReason,
            ReadBlockedReason: _ => tab.ReadRestoreBlockedReasonAsync(),
            CancelText: "Keep",
            CancelIsDefault: true));
        if (!undo.Confirmed)
        {
            main.StatusMessage = $"{summary} Backup: {result.Backup.RefName}";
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
                var collisionsText = scan.Files.Count > 0 ? CollisionsText : null;
                main.BeginDialog(tab);
                var dialog = await dialogs.ConfirmOptionAsync(new ConfirmOptionRequest(
                    "Undo history edit",
                    changed ? "There are new commits or changes since the rewrite." : $"Reset hard to {result.Backup.ShortSha}?",
                    string.Join(" ", new[] { resetText, collisionsText }.OfType<string>()),
                    "Undo",
                    Dangerous: true,
                    scan.Files,
                    Option: dirty ? StashBeforeResetOption : null,
                    BlockedReason: scan.Refusal,
                    ReadBlockedReason: stash => tab.ReadRestoreRefusalAsync(result.Backup.RefName, stash)));
                if (!dialog.Confirmed)
                {
                    return;
                }

                stashLocalChanges = dialog.OptionChecked;
            }
        }
        catch (GitException exception)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Undo history edit", UiErrors.Format(exception));
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logCritical("Undo history edit", exception);
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Undo history edit", UiErrors.Format(exception));
            return;
        }

        await ResetToBackupAsync(tab, "Undo history edit", "Undo", result.Backup.RefName, stashLocalChanges);
    }

    private async Task ResetToBackupAsync(
        RepoTabViewModel tab,
        string title,
        string confirmText,
        string backupRef,
        bool stashLocalChanges)
    {
        if (!await ConfirmPublishedLossAsync(tab, title, confirmText, backupRef))
        {
            return;
        }

        string? stash = null;
        var error = await operations.RunAsync(tab, ProgressTitle.For(title), (output, token) =>
            tab.UndoRewriteAsync(backupRef, stashLocalChanges, name => stash = name, output, token));
        if (stash is not null)
        {
            var content = stashLocalChanges ? "Your local changes are" : "The replaced files are";
            main.StatusMessage = error is null
                ? $"{content} in the stash \"{stash}\"."
                : $"{title} failed. Your changes are in the stash \"{stash}\".";
        }
    }

    // Commits can be pushed while a dialog is open, so this reads again after each answer.
    private async Task<bool> ConfirmPublishedLossAsync(
        RepoTabViewModel tab,
        string title,
        string confirmText,
        string backupRef)
    {
        IReadOnlyList<string> warned = [];
        while (true)
        {
            IReadOnlyList<string> commits;
            try
            {
                commits = await new RewriteOps(tab.Session.Runner).ReadPublishedLossAsync(tab.RepoPath, backupRef);
            }
            catch (GitException exception)
            {
                main.BeginDialog(tab);
                await dialogs.ShowErrorAsync(title, UiErrors.Format(exception));
                return false;
            }

            if (!commits.Except(warned).Any())
            {
                return true;
            }

            var one = commits.Count == 1;
            var them = one ? "it" : "them";
            main.BeginDialog(tab);
            if (!await dialogs.ConfirmAsync(new ConfirmRequest(
                title,
                $"The reset removes {commits.Count} {(one ? "commit that is" : "commits that are")} already on a remote. Continue?",
                $"The remote keeps {them}. If you pushed this branch with {them}, git refuses the next normal push.",
                confirmText,
                Dangerous: true,
                commits)))
            {
                return false;
            }

            warned = commits;
        }
    }

    private async Task<RewriteEligibility?> EnsureRewriteReadyAsync(RepoTabViewModel tab, HistoryRow commit)
    {
        await tab.RefreshStatusAsync();
        if (tab.HasOperationBanner)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Rewrite history", DisabledActionRules.RewriteBlockedReason(true)!);
            return null;
        }

        var eligibility = await tab.CheckRewriteEligibilityAsync(commit);
        if (!eligibility.CanRewrite)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync(
                "Rewrite history",
                eligibility.Reason ?? "This commit cannot be rewritten.");
            return null;
        }

        return eligibility;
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
}
