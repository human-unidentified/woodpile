using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Create, show, apply, pop and drop stashes.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class StashFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    public async Task CreateAsync(RepoTabViewModel tab)
    {
        main.BeginDialog(tab);
        var result = await dialogs.ShowStashAsync(new StashDialogRequest());
        if (result is null)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Stashing"),
            (output, token) => tab.CreateStashAsync(result.Message, result.IncludeUntracked, output, token));
    }

    public async Task ShowDiffAsync(RepoTabViewModel tab, StashItem entry)
    {
        try
        {
            using var diff = new DiffPreviewViewModel(
                main.Diff,
                tab,
                (whitespace, maxFileBytes, token) => new StashOps(tab.Session.Runner)
                    .ReadDiffAsync(tab.RepoPath, entry.Sha, maxFileBytes, whitespace, token),
                "No changes.");
            await diff.LoadAsync();
            main.BeginDialog(tab);
            await dialogs.ShowDiffWindowAsync(new DiffWindowDialogRequest("Stash diff", entry.Display, diff));
        }
        catch (GitException exception)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Stash diff", UiErrors.Format(exception));
        }
    }

    public Task ApplyAsync(RepoTabViewModel tab, StashItem entry) =>
        operations.RunAsync(
            tab,
            ProgressTitle.For("Apply"),
            (output, token) => tab.ApplyStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));

    public Task PopAsync(RepoTabViewModel tab, StashItem entry) =>
        operations.RunAsync(
            tab,
            ProgressTitle.For("Pop"),
            (output, token) => tab.PopStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));

    public async Task DropAsync(RepoTabViewModel tab, StashItem entry)
    {
        main.BeginDialog(tab);
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Drop stash",
            $"Drop {entry.RefName}: {entry.Message}?",
            "Woodpile keeps a backup. You can restore it in Actions > Backups…",
            "Drop stash",
            Dangerous: true));
        if (!confirm)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Drop stash"),
            (output, token) => tab.DropStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
    }
}
