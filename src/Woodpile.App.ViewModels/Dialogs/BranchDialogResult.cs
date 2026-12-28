namespace Woodpile.App.ViewModels.Dialogs;

public sealed record BranchDialogResult(string Name, bool Checkout, bool UseSelectedCommit);
