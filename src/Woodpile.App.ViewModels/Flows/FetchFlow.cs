using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

public sealed class FetchFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    public async Task RunAsync(RepoTabViewModel tab)
    {
        main.BeginDialog(tab);
        var result = await dialogs.ShowFetchAsync(new FetchDialogRequest(
            main.FetchFromAllRemotes, main.FetchPrune, main.FetchAllTags, main.FetchOverwriteTags));
        if (result is null)
        {
            return;
        }

        main.FetchFromAllRemotes = result.FetchAllRemotes;
        main.FetchPrune = result.Prune;
        main.FetchAllTags = result.FetchAllTags;
        main.FetchOverwriteTags = result.ForceTags;
        main.PersistPreferences();
        var options = new FetchOptions(result.FetchAllRemotes, result.Prune, result.FetchAllTags, result.ForceTags);
        await operations.RunAsync(tab, ProgressTitle.Fetch, (output, token) => tab.FetchAsync(options, output, token), kind: ProgressKind.Network);
    }
}
