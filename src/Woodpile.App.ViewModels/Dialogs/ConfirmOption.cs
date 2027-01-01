namespace Woodpile.App.ViewModels.Dialogs;

public sealed record ConfirmOption(string Label, string Tooltip, string? OffWarning = null, bool IsChecked = true);
