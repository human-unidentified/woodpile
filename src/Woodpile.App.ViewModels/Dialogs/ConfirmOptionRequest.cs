namespace Woodpile.App.ViewModels.Dialogs;

public sealed record ConfirmOptionRequest(
    string Title,
    string Question,
    string? Detail,
    string ConfirmText,
    bool Dangerous,
    IReadOnlyList<string>? Items = null,
    ConfirmOption? Option = null,
    string? BlockedReason = null,
    Func<bool, Task<string?>>? ReadBlockedReason = null,
    string CancelText = "Cancel",
    bool CancelIsDefault = false);
