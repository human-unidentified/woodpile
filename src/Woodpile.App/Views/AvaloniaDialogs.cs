using Avalonia.Controls;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

/// <param name="owner">Read for each dialog: the view models exist before the main window.</param>
public sealed class AvaloniaDialogs(Func<Window?> owner) : IDialogs
{
    private Window Owner => owner() ?? throw new InvalidOperationException("The main window does not exist yet.");

    public Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request) =>
        new PushDialog(request).ShowDialog<PushDialogResult?>(Owner);

    public Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request) =>
        new PullDialog(request).ShowDialog<PullDialogResult?>(Owner);

    public Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request) =>
        new MergeDialog(request).ShowDialog<MergeDialogResult?>(Owner);

    public Task<bool> ConfirmAsync(ConfirmRequest request) =>
        new ConfirmDialog(request.Title, request.Question, request.Detail, request.ConfirmText, request.Dangerous)
            .ShowDialog<bool>(Owner);

    public Task ShowErrorAsync(string title, string message) => new ErrorDialog(title, message).ShowDialog(Owner);
}
