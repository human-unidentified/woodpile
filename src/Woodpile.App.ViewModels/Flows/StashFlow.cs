using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Create, show, apply, pop and drop stashes, and restore one file of a stash.</summary>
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

    public async Task RestoreFileAsync(RepoTabViewModel tab, StashItem entry)
    {
        IReadOnlyList<StashFile> files;
        try
        {
            files = await new StashOps(tab.Session.Runner).ReadFilesAsync(tab.RepoPath, entry.Sha);
        }
        catch (GitException exception)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("Restore file", UiErrors.Format(exception));
            return;
        }

        main.BeginDialog(tab);
        if (await dialogs.ShowStashFileAsync(new StashFileDialogRequest(entry.Display, files)) is not { } file)
        {
            return;
        }

        var replace = StashOps.IsOnDisk(tab.RepoPath, file.Path);
        if (replace)
        {
            main.BeginDialog(tab);
            var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
                "Restore file",
                $"Replace {file.Path} with the version from the stash?",
                "Woodpile keeps a backup of the current file. You can restore it in Actions > Backups…",
                "Replace file",
                Dangerous: true));
            if (!confirm)
            {
                return;
            }
        }

        var error = await operations.RunAsync(
            tab,
            ProgressTitle.For("Restore file"),
            (output, token) => tab.RestoreStashFileAsync(entry.Entry, file, replace, output, token),
            closeOnSuccess: true);
        if (string.IsNullOrEmpty(error))
        {
            main.StatusMessage = $"Restored {file.Path} from {entry.RefName}.";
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
