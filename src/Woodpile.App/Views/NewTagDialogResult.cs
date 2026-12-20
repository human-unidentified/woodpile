namespace Woodpile.App.Views;

public sealed record NewTagDialogResult(
    string Name,
    string Message,
    bool PushToRemote);
