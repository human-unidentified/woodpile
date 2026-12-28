namespace Woodpile.App.ViewModels.Dialogs;

public sealed record NewTagDialogRequest(
    string ShortSha,
    string Subject,
    string? PushRemote,
    IReadOnlyList<string> ExistingTagNames,
    Func<string, CancellationToken, Task<bool>>? ValidateName = null);
