using System.ComponentModel;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Merge from the toolbar and the menus.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class MergeFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    /// <summary>The branches for the picker of the Merge button.</summary>
    /// <returns>Null when there is nothing to pick. An error is shown then.</returns>
    public async Task<IReadOnlyList<MergeCandidate>?> ReadCandidatesAsync(RepoTabViewModel tab)
    {
        try
        {
            var candidates = MergeCandidate.From(await tab.Session.ReadRefsAsync(), tab.BranchName);
            if (candidates.Count == 0)
            {
                await ShowErrorAsync(tab, "No branches available to merge.");
                return null;
            }

            main.BeginDialog(tab);
            return candidates;
        }
        catch (GitException exception)
        {
            await ShowErrorAsync(tab, UiErrors.Format(exception));
            return null;
        }
    }

    public async Task ConfirmAndMergeAsync(RepoTabViewModel tab, string sourceRef, string? sourceLabel = null)
    {
        await tab.RefreshStatusAsync();
        var conflicts = await ReadConflictsAsync(tab, sourceRef);
        var request = new MergeDialogRequest(sourceLabel ?? sourceRef, tab.BranchName, conflicts);
        main.BeginDialog(tab);
        var result = await dialogs.ShowMergeAsync(request);
        if (result is null)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Merging"),
            (output, token) => tab.MergeBranchAsync(sourceRef, result.Mode, output, token));
    }

    private static async Task<IReadOnlyList<string>?> ReadConflictsAsync(RepoTabViewModel tab, string sourceRef)
    {
        if (tab.HasOperationBanner)
        {
            return null;
        }

        // A slow trial merge must not keep the dialog away.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var preview = await new ConflictPreviewOps(tab.Session.Runner)
                .TryReadAsync(tab.RepoPath, "HEAD", sourceRef, timeout.Token);
            return preview is { HasConflicts: true } ? preview.Files : null;
        }
        catch (Exception exception) when (exception is GitException or OperationCanceledException or IOException or Win32Exception)
        {
            // The preview is only a hint, and the command log has the failure.
            return null;
        }
    }

    private Task ShowErrorAsync(RepoTabViewModel tab, string message)
    {
        main.BeginDialog(tab);
        return dialogs.ShowErrorAsync("Merge", message);
    }
}
