namespace Woodpile.App.ViewModels;

internal sealed record FileHistoryRestoreState(
    IReadOnlyList<string> SelectedShas,
    FileHistoryPlace? Anchor,
    int SelectionIntentVersion,
    int ScrollIntentVersion);
