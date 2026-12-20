namespace Woodpile.App.Views;

public sealed record CheckoutRemoteDialogResult(string LocalBranchName, bool Track, bool CheckoutExisting);
