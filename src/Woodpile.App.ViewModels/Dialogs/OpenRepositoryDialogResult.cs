namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Name">Null when the user did not change the name. Empty means the folder name.</param>
public sealed record OpenRepositoryDialogResult(string Folder, string? Name);
