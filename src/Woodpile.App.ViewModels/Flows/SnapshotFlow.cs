using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The list of the snapshots of unsaved work and its actions.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class SnapshotFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    Action<string, Exception> logCritical)
{
    public async Task OpenAsync(RepoTabViewModel tab)
    {
        string? notice = null;
        while (true)
        {
            SnapshotsDialogRequest request;
            try
            {
                request = await ReadRequestAsync(tab, notice);
            }
            catch (Exception exception) when (IsReadError(exception))
            {
                logCritical("Read snapshots", exception);
                main.BeginDialog(tab);
                await dialogs.ShowErrorAsync("Snapshots", UiErrors.Message("Could not read the snapshots."));
                return;
            }

            main.BeginDialog(tab);
            var action = await dialogs.ShowSnapshotsAsync(request);
            notice = null;
            switch (action)
            {
                case { Kind: SnapshotActionKind.Save }:
                    notice = await SaveAsync(tab);
                    if (notice is null)
                    {
                        return;
                    }

                    break;
                case { Kind: SnapshotActionKind.Restore, Snapshot: { } snapshot }:
                    await RestoreAsync(tab, snapshot);
                    return;
                case { Kind: SnapshotActionKind.Delete, Snapshot: { } snapshot }:
                    if (!await DeleteAsync(tab, snapshot))
                    {
                        return;
                    }

                    break;
                case { Kind: SnapshotActionKind.DeleteOld }:
                    if (!await DeleteOldAsync(tab, request.Old))
                    {
                        return;
                    }

                    break;
                default:
                    return;
            }
        }
    }

    private async Task<SnapshotsDialogRequest> ReadRequestAsync(RepoTabViewModel tab, string? notice)
    {
        var snapshots = await new SnapshotOps(tab.Session.Runner).ListAsync(tab.RepoPath);
        var old = SnapshotOps.SelectOld(snapshots, main.Snapshots.KeepDays, main.Snapshots.KeepCount, DateTimeOffset.Now);
        return new SnapshotsDialogRequest(snapshots, old, await tab.ReadRestoreBlockedReasonAsync(), notice);
    }

    /// <returns>The text for the user, or null after an error.</returns>
    private async Task<string?> SaveAsync(RepoTabViewModel tab)
    {
        SnapshotResult? result = null;
        var error = await operations.RunAsync(tab, ProgressTitle.For("Save snapshot"), (_, token) =>
            tab.ExecuteAndRefreshAsync(
                async commandToken => result = await Task.Run(
                    () => new SnapshotOps(tab.Session.Runner).CreateAsync(
                        tab.RepoPath,
                        tab.Session.GitDir,
                        SnapshotKind.Manual,
                        main.Snapshots.MaxFileBytes,
                        cancellationToken: commandToken),
                    CancellationToken.None),
                token));
        if (!string.IsNullOrEmpty(error) || result is null)
        {
            return null;
        }

        var skipped = result.SkippedFiles.Count == 0
            ? string.Empty
            : $" Skipped {SnapshotText.Files(result.SkippedFiles.Count)}: too large, locked, in a linked folder or not a valid name on Windows.";
        return (result.Snapshot is { } snapshot
            ? $"Saved a snapshot with {SnapshotText.Files(snapshot.FileCount)}."
            : "There is no new unsaved work to save.") + skipped;
    }

    /// <summary>Asks first, then restores the files of the snapshot.</summary>
    public async Task RestoreAsync(RepoTabViewModel tab, WorktreeSnapshot snapshot)
    {
        var snapshots = new SnapshotOps(tab.Session.Runner);
        IReadOnlyList<string> files;
        try
        {
            files = await snapshots.ReadFilesAsync(tab.RepoPath, snapshot);
        }
        catch (Exception exception) when (IsReadError(exception))
        {
            logCritical("Read snapshot", exception);
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Restore snapshot", UiErrors.Message("Could not read the snapshot."));
            return;
        }

        main.BeginDialog(tab);
        if (files.Count == 0)
        {
            await dialogs.ShowErrorAsync("Restore snapshot", "This snapshot has no files to restore. It has only deleted files.");
            return;
        }

        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Restore snapshot",
            $"Restore {SnapshotText.Files(files.Count)} from the snapshot of {SnapshotText.Time(snapshot)}?",
            "The current content of these files is replaced. Woodpile saves it in a new snapshot first. Other files stay as they are.",
            "Restore",
            Dangerous: true,
            files));
        if (!confirm)
        {
            return;
        }

        SnapshotRestoreResult? result = null;
        var error = await operations.RunAsync(tab, ProgressTitle.For("Restore snapshot"), (_, token) =>
            tab.ExecuteAndRefreshAsync(
                async commandToken => result = await Task.Run(
                    () => snapshots.RestoreAsync(
                        tab.RepoPath,
                        tab.Session.GitDir,
                        snapshot,
                        main.Snapshots.MaxFileBytes,
                        commandToken),
                    CancellationToken.None),
                token));
        if (string.IsNullOrEmpty(error) && result is not null)
        {
            main.StatusMessage = $"Restored {SnapshotText.Files(result.FileCount)}. The content before the restore is in Actions > Snapshots….";
        }
    }

    /// <summary>Asks first, then deletes the snapshot.</summary>
    /// <returns>False after an error.</returns>
    public async Task<bool> DeleteAsync(RepoTabViewModel tab, WorktreeSnapshot snapshot)
    {
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Delete snapshot",
            $"Delete the snapshot of {SnapshotText.Time(snapshot)} with {SnapshotText.Files(snapshot.FileCount)}?",
            "You cannot restore it after that. The files in the repository do not change.",
            "Delete",
            Dangerous: true));
        return !confirm || await DeleteAsync(tab, "Delete snapshot", [snapshot]);
    }

    private async Task<bool> DeleteOldAsync(RepoTabViewModel tab, IReadOnlyList<WorktreeSnapshot> old)
    {
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Delete old snapshots",
            old.Count == 1 ? "Delete 1 old snapshot?" : $"Delete {old.Count} old snapshots?",
            "You cannot restore them after that. Settings > General has the limits.",
            "Delete",
            Dangerous: true,
            old.Select(snapshot => $"{SnapshotText.Time(snapshot)}  {snapshot.Branch}  {SnapshotText.Description(snapshot)}").ToList()));
        return !confirm || await DeleteAsync(tab, "Delete old snapshots", old);
    }

    private async Task<bool> DeleteAsync(RepoTabViewModel tab, string title, IReadOnlyList<WorktreeSnapshot> snapshots) =>
        string.IsNullOrEmpty(await operations.RunAsync(tab, ProgressTitle.For(title), (_, token) =>
            tab.ExecuteAndRefreshAsync(
                commandToken => new SnapshotOps(tab.Session.Runner).DeleteAsync(tab.RepoPath, snapshots, commandToken),
                token)));

    private static bool IsReadError(Exception exception) =>
        exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception;
}
