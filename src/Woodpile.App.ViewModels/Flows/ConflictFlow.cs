using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Conflict actions and the abort, skip and continue buttons of the operation banner.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class ConflictFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    Action<string, Exception> logCritical)
{
    private enum Resolution
    {
        Ours,
        Theirs,
        MarkResolved,
    }

    public Task UseOursAsync(RepoTabViewModel tab, ConflictFileItem item) =>
        tab.DialogCommands.RunAsync(() => ResolveAsync(tab, item, Resolution.Ours));

    public Task UseTheirsAsync(RepoTabViewModel tab, ConflictFileItem item) =>
        tab.DialogCommands.RunAsync(() => ResolveAsync(tab, item, Resolution.Theirs));

    public Task MarkResolvedAsync(RepoTabViewModel tab, ConflictFileItem item) =>
        tab.DialogCommands.RunAsync(() => ResolveAsync(tab, item, Resolution.MarkResolved));

    public async Task UndoResolvedAsync(RepoTabViewModel tab, ConflictFileItem item)
    {
        await operations.RunAsync(tab, ProgressTitle.For("Undo resolve"), (output, token) => tab.UnresolveConflictAsync(item.Path, token));
        if (!tab.ConflictFiles.Any(file => file.IsOpen && file.Path == item.Path))
        {
            main.StatusMessage = $"Nothing to undo for {item.Path}.";
        }
    }

    public Task AbortAsync(RepoTabViewModel tab) => tab.DialogCommands.RunAsync(() => operations.ConfirmAndAbortAsync(tab));

    public Task SkipAsync(RepoTabViewModel tab) => tab.DialogCommands.RunAsync(() => ConfirmAndSkipAsync(tab));

    private async Task ConfirmAndSkipAsync(RepoTabViewModel tab)
    {
        var shown = tab.ShownOperation;
        var operation = tab.SkipOperationNoun;
        var loss = OperationBannerFormatter.SkipLoss(shown.State);
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            $"Skip {operation}",
            $"Skip this {operation}?",
            $"The {operation} is dropped. {loss}",
            $"Skip {operation}",
            Dangerous: true));
        if (!confirm)
        {
            return;
        }

        await operations.RunAsync(tab, ProgressTitle.For("Skip"), (output, token) => tab.SkipOperationAsync(shown, output, token));
    }

    public async Task ContinueAsync(RepoTabViewModel tab)
    {
        var shown = tab.ShownOperation;
        await operations.RunAsync(tab, ProgressTitle.For("Continue"), (output, token) => tab.ContinueOperationAsync(shown, output, token));
    }

    private async Task ResolveAsync(RepoTabViewModel tab, ConflictFileItem item, Resolution resolution)
    {
        var shown = tab.ShownOperation;
        var allowConflictMarkers = false;
        if (resolution == Resolution.MarkResolved)
        {
            bool hasConflictMarkers;
            try
            {
                hasConflictMarkers = await tab.HasConflictMarkersAsync(item.Path);
            }
            catch (Exception exception)
            {
                main.BeginDialog(tab);
                await dialogs.ShowErrorAsync("Resolve conflict", exception.Message);
                return;
            }

            if (hasConflictMarkers)
            {
                main.BeginDialog(tab);
                var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
                    "Resolve conflict",
                    $"\"{item.Path}\" still contains conflict markers. Mark it resolved anyway?",
                    null,
                    "Resolve anyway",
                    Dangerous: true));
                if (!confirm)
                {
                    return;
                }

                allowConflictMarkers = true;
            }
        }

        if (resolution is Resolution.Ours or Resolution.Theirs && !await ConfirmTakeSideAsync(tab, item, resolution))
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Resolve conflict"),
            (_, token) => resolution == Resolution.MarkResolved
                ? tab.MarkConflictResolvedAsync(item.Path, shown, allowConflictMarkers, token)
                : tab.TakeConflictSideAsync(item.Path, resolution == Resolution.Ours, shown, token));
    }

    private async Task<bool> ConfirmTakeSideAsync(RepoTabViewModel tab, ConflictFileItem item, Resolution resolution)
    {
        var ours = resolution == Resolution.Ours;
        ConflictSides sides;
        try
        {
            sides = await tab.ReadConflictSidesAsync(item.Path);
        }
        catch (Exception exception)
        {
            logCritical("Resolve conflict: read conflict sides", exception);
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Resolve conflict", UiErrors.Message("Could not read the conflict."));
            return false;
        }

        var side = ours ? "our" : "their";
        var sideExists = ours ? sides.HasOurs : sides.HasTheirs;
        var (question, confirmText) = sideExists
            ? ($"Replace the file with {side} version?", ours ? "Use ours" : "Use theirs")
            : ($"Delete the file? {(ours ? "Our" : "Their")} side deleted it.", "Delete file");
        main.BeginDialog(tab);
        return await dialogs.ConfirmAsync(new ConfirmRequest(
            "Resolve conflict",
            question,
            $"Your edits in \"{item.Path}\" are lost.",
            confirmText,
            Dangerous: true));
    }
}
