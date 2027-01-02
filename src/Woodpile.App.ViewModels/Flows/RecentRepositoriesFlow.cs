using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Lists the recent repositories and opens the one that the user chooses.</summary>
// No ConfigureAwait(false) here: the dialog and the bound properties need the UI thread.
public sealed class RecentRepositoriesFlow(MainWindowViewModel main, IDialogs dialogs)
{
    public async Task ShowAsync()
    {
        var path = await dialogs.ShowRecentRepositoriesAsync(
            new RecentRepositoriesDialogRequest(main.GetRecentRepositoryRows(), main.RemoveRecentRepository, main.ReadBranch));
        if (path is not null)
        {
            await OpenAsync(path);
        }
    }

    public async Task OpenAsync(string path)
    {
        if (!await main.IsDeletedFolderAsync(path))
        {
            await main.OpenRepositoryAsync(path);
            return;
        }

        if (await dialogs.ConfirmAsync(new ConfirmRequest(
            "Recent repositories",
            "Remove this repository from the list?",
            $"The folder does not exist:{Environment.NewLine}{path}",
            "Remove",
            Dangerous: false)))
        {
            main.RemoveRecentRepository(path);
        }
    }
}
