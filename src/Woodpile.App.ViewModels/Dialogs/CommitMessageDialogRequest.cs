namespace Woodpile.App.ViewModels.Dialogs;

public sealed record CommitMessageDialogRequest(
    string Title,
    string InitialMessage,
    int GuideColumn,
    bool ShowGuide,
    FontSelection Font,
    Func<string, string?> BlockedReason);
