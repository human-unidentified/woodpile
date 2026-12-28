namespace Woodpile.App.ViewModels.Dialogs;

public sealed record DeleteTagDialogRequest(string TagName, string? RemoteName = null);
