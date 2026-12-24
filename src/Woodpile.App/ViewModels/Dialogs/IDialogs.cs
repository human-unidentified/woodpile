namespace Woodpile.App.ViewModels.Dialogs;

/// <summary>The dialogs that a view model can open over the main window.</summary>
public interface IDialogs
{
    Task<bool> ConfirmAsync(ConfirmRequest request);

    Task ShowErrorAsync(string title, string message);
}
