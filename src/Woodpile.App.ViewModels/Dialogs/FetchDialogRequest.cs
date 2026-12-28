namespace Woodpile.App.ViewModels.Dialogs;

public sealed record FetchDialogRequest(bool FetchAllRemotes, bool Prune, bool FetchAllTags, bool ForceTags);
