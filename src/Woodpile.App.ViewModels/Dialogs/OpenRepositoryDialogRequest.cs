namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="SavedName">The name that Woodpile has for a folder, or empty. It reads no disk.</param>
public sealed record OpenRepositoryDialogRequest(Func<string, string> SavedName);
