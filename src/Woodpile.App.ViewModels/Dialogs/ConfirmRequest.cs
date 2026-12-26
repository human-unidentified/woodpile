namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Dangerous">True keeps Cancel as the default button.</param>
/// <param name="Items">What the action changes or loses, one line each.</param>
public sealed record ConfirmRequest(
    string Title,
    string Question,
    string? Detail,
    string ConfirmText,
    bool Dangerous,
    IReadOnlyList<string>? Items = null);
