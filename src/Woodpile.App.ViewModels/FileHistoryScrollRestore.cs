namespace Woodpile.App.ViewModels;

internal sealed record FileHistoryScrollRestore(
    FileHistoryPlace Target,
    long RunVersion,
    long ContextVersion,
    int ScrollIntentVersion,
    bool IsNearest);
