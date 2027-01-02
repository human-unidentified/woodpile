using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Asks for a folder and a name, and opens the repository.</summary>
// No ConfigureAwait(false) here: the dialog and the bound properties need the UI thread.
public sealed class OpenRepositoryFlow(MainWindowViewModel main, IDialogs dialogs)
{
    public async Task RunAsync()
    {
        var result = await dialogs.ShowOpenRepositoryAsync(
            new OpenRepositoryDialogRequest(folder => main.GetRepositorySettings(folder).DisplayName));
        if (result is null)
        {
            return;
        }

        var tab = await main.OpenRepositoryAsync(result.Folder);
        if (tab is not null && result.Name is { } name)
        {
            // The chosen folder can be a subfolder, so the name goes to the folder of the tab.
            main.SetRepositoryDisplayName(tab.RepoPath, name);
        }
    }
}
