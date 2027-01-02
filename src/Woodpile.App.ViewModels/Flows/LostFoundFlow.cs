using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The window with everything that Woodpile can bring back: lost commits and stashes, backups and snapshots.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class LostFoundFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    Action<string, Exception> logCritical)
{
    public async Task OpenAsync(RepoTabViewModel tab)
    {
        var request = new LostFoundDialogRequest(
            await ReadAsync("Read backups", tab.GetRewriteBackupsAsync),
            tab.LocalBranchNames.ToList(),
            await ReadAsync("Read snapshots", () => new SnapshotOps(tab.Session.Runner).ListAsync(tab.RepoPath)),
            await tab.ReadRestoreBlockedReasonAsync(),
            token => ReadAsync("Read lost commits", () => new LostFoundOps(tab.Session.Runner).ReadAsync(tab.RepoPath, token)));
        main.BeginDialog(tab);
        switch (await dialogs.ShowLostFoundAsync(request))
        {
            case { Backup: { } backup }:
                await main.Rewrite.RunBackupActionAsync(tab, backup);
                break;
            case { Snapshot: { Kind: SnapshotActionKind.Restore, Snapshot: { } snapshot } }:
                await main.SnapshotList.RestoreAsync(tab, snapshot);
                break;
            case { Snapshot: { Kind: SnapshotActionKind.Delete, Snapshot: { } snapshot } }:
                await main.SnapshotList.DeleteAsync(tab, snapshot);
                break;
            case { Lost: { IsStash: true } stash }:
                await RestoreStashAsync(tab, stash);
                break;
            case { Lost: { } commit }:
                await RestoreBranchAsync(tab, commit);
                break;
        }
    }

    internal static string UniqueBranchName(string shortSha, IReadOnlyCollection<string> existing)
    {
        // A branch "recovered" and a branch "recovered/x" cannot both exist.
        var start = existing.Contains("recovered", StringComparer.OrdinalIgnoreCase) ? "recovered-" : "recovered/";
        var name = start + shortSha;
        for (var number = 2; existing.Contains(name, StringComparer.OrdinalIgnoreCase); number++)
        {
            name = $"{start}{shortSha}-{number}";
        }

        return name;
    }

    private async Task RestoreBranchAsync(RepoTabViewModel tab, LostCommit commit)
    {
        var branches = await tab.GetLocalBranchNamesAsync();
        main.BeginDialog(tab);
        var name = await dialogs.ShowRestoreBranchAsync(new RestoreBranchDialogRequest(
            commit,
            UniqueBranchName(commit.ShortSha, branches),
            branches,
            (text, token) => new BranchOps(tab.Session.Runner).IsValidNameAsync(tab.RepoPath, text, token)));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var error = await operations.RunAsync(tab, ProgressTitle.For("Restore as branch"), (_, token) =>
            main.CreateBranchAsync(tab, name, checkout: false, commit.Sha, token));
        if (string.IsNullOrEmpty(error))
        {
            main.StatusMessage = $"Restored commit {commit.ShortSha} as branch {name}.";
        }
    }

    private async Task RestoreStashAsync(RepoTabViewModel tab, LostCommit stash)
    {
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Restore as stash",
            $"Add the stash {stash.ShortSha} to the stash list again?",
            "Your files do not change. You can apply the stash later.",
            "Restore",
            Dangerous: true,
            [stash.Subject]));
        if (!confirm)
        {
            return;
        }

        var error = await operations.RunAsync(tab, ProgressTitle.For("Restore as stash"), (_, token) =>
            tab.ExecuteAndRefreshAsync(
                commandToken => new LostFoundOps(tab.Session.Runner).RestoreStashAsync(tab.RepoPath, stash, commandToken),
                token));
        if (string.IsNullOrEmpty(error))
        {
            main.StatusMessage = $"Restored the stash \"{stash.Subject}\".";
        }
    }

    /// <returns>Null after an error, so one list that git cannot read does not hide the others.</returns>
    private async Task<T?> ReadAsync<T>(string what, Func<Task<T>> read)
        where T : class
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logCritical(what, exception);
            return null;
        }
    }
}
