namespace Woodpile.App.ViewModels.Dialogs;

public sealed record NewTagDialogResult(
    string Name,
    string Message,
    bool PushToRemote);
