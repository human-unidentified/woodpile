namespace Woodpile.App.ViewModels.Dialogs;

/// <summary>Asks the system save picker for a path. <paramref name="SuggestedFileName"/> is a safe file name, never a path.</summary>
public sealed record SaveFileDialogRequest(string Title, string SuggestedFileName);
