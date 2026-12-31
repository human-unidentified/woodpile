using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The copies that stayed after a discard that did not finish. Nothing happens without a button of the user.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class DiscardCopyFlow(
    MainWindowViewModel main,
    OperationRunner operations,
    IDialogs dialogs,
    IPlatformShell shell)
{
    public async Task OpenAsync(RepoTabViewModel tab)
    {
        // A comparison comes back to the list.
        while (await ShowListAsync(tab) is { } action)
        {
            try
            {
                if (action.Kind == DiscardCopyActionKind.Compare)
                {
                    await CompareAsync(tab, action.Copy);
                    continue;
                }

                if (action.Kind == DiscardCopyActionKind.Restore)
                {
                    await RestoreAsync(tab, action.Copy);
                }
                else
                {
                    await DeleteAsync(tab, action.Copy);
                }
            }
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                main.BeginDialog(tab);
                await dialogs.ShowErrorAsync("Discard copies", UiErrors.Format(exception));
            }

            return;
        }
    }

    private async Task<DiscardCopiesDialogResult?> ShowListAsync(RepoTabViewModel tab)
    {
        await tab.DiscardCopies.RefreshAsync();
        var copies = tab.DiscardCopies.Copies;
        if (copies.Count == 0)
        {
            return null;
        }

        var states = await Task.Run(() => copies.Select(copy => DiscardCopyOps.ReadState(tab.RepoPath, copy)).ToList());
        main.BeginDialog(tab);
        return await dialogs.ShowDiscardCopiesAsync(new DiscardCopiesDialogRequest(copies, states));
    }

    private async Task CompareAsync(RepoTabViewModel tab, DiscardCopy copy)
    {
        async Task<IReadOnlyList<DiffLine>> ReadAsync(int? maxFileBytes)
        {
            var files = await new DiffParser(tab.Session.Runner)
                .ReadFileDiffAsync(tab.RepoPath, copy.Name, copy.CopyPath, maxFileBytes);
            return PreviewDiffLines.Build(files, "No text changes. The files differ in their bytes.", nameOneFile: false).Lines;
        }

        var lines = await ReadAsync(DiffParser.MaxFileDiffBytes);
        main.BeginDialog(tab);
        await dialogs.ShowDiffPreviewAsync(new DiffPreviewDialogRequest(
            "Compare discard copy",
            $"{copy.Name}: \"-\" is the file now, \"+\" is the discard copy.",
            lines,
            () => ReadAsync(null)));
    }

    private async Task RestoreAsync(RepoTabViewModel tab, DiscardCopy copy)
    {
        var written = string.Empty;
        var error = await operations.RunAsync(tab, ProgressTitle.For("Restore discard copy"), (_, token) =>
            tab.ExecuteAndRefreshAsync(
                async _ => written = await Task.Run(() => DiscardCopyOps.Restore(tab.RepoPath, copy)),
                token));
        if (error is null)
        {
            main.StatusMessage = $"Restored the discard copy to '{written}'.";
        }
    }

    private async Task DeleteAsync(RepoTabViewModel tab, DiscardCopy copy)
    {
        main.BeginDialog(tab);
        if (!await dialogs.ConfirmAsync(new ConfirmRequest(
            "Delete discard copy",
            $"Delete the discard copy of '{copy.Name}'?",
            $"The copy moves to the {PlatformShell.TrashName}. The file in the repository does not change.",
            "Delete",
            Dangerous: true)))
        {
            return;
        }

        await Task.Run(() => DiscardCopyOps.Delete(copy, shell));
        await tab.DiscardCopies.RefreshAsync();
    }
}
