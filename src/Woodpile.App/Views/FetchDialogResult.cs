namespace Woodpile.App.Views;

public sealed record FetchDialogResult(bool FetchAllRemotes, bool Prune, bool FetchAllTags, bool ForceTags);
