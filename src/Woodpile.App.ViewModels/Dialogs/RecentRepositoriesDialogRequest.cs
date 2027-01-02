namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Remove">Removes a path from the list while the dialog is open.</param>
/// <param name="ReadBranch">Reads the branch of a path from disk. It can block, so call it off the UI thread.</param>
public sealed record RecentRepositoriesDialogRequest(
    IReadOnlyList<RecentRepositoryRow> Rows,
    Action<string> Remove,
    Func<string, string?> ReadBranch);
