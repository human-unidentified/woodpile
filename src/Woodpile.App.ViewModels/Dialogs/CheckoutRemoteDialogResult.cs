namespace Woodpile.App.ViewModels.Dialogs;

public sealed record CheckoutRemoteDialogResult(string LocalBranchName, bool Track, bool CheckoutExisting);
