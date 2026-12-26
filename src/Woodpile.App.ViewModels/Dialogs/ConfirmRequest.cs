namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Dangerous">True keeps Cancel as the default button.</param>
public sealed record ConfirmRequest(
    string Title,
    string Question,
    string? Detail,
    string ConfirmText,
    bool Dangerous);
