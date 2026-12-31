namespace Woodpile.App.ViewModels.Dialogs;

public sealed record DiffWindowDialogRequest(string Title, string Header, DiffPreviewViewModel Diff);
