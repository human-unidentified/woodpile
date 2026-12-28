namespace Woodpile.App.ViewModels.Dialogs;

public sealed record FetchDialogResult(bool FetchAllRemotes, bool Prune, bool FetchAllTags, bool ForceTags);
