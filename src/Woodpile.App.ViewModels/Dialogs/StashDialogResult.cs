namespace Woodpile.App.ViewModels.Dialogs;

public sealed record StashDialogResult(
    string Message,
    bool IncludeUntracked);
