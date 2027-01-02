namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Remove">Removes a path from the list while the dialog is open.</param>
public sealed record RecentRepositoriesDialogRequest(IReadOnlyList<RecentRepositoryRow> Rows, Action<string> Remove);
