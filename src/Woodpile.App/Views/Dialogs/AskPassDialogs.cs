using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

internal static class AskPassDialogs
{
    /// <summary>Shows a question of git or ssh over the top dialog of the window. Null means no.</summary>
    public static Task<string?> ShowAsync(Window? window, AskPassQuestion question, CancellationToken cancellationToken) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (window is not { IsVisible: true } owner || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            while (owner.OwnedWindows.LastOrDefault(child => child.IsVisible) is { } child)
            {
                owner = child;
            }

            // Here and not in AskPassServer: the settings belong to the UI thread.
            if (window.DataContext is MainWindowViewModel viewModel)
            {
                question = question.WithRepositoryName(viewModel.GetRepositorySettings(question.Folder).DisplayName);
            }

            if (question.Kind != AskPassKind.HostKey)
            {
                return await ShowAsync<string?>(new AskPassDialog(question), owner, cancellationToken);
            }

            var dialog = new ConfirmDialog(
                question.Title,
                "Trust this host?",
                question.Text + "\n\nCompare the fingerprint with the one that the owner of the host publishes.",
                question.ConfirmText,
                dangerous: true);
            return await ShowAsync<bool>(dialog, owner, cancellationToken) ? "yes" : null;
        });

    private static async Task<T> ShowAsync<T>(Window dialog, Window owner, CancellationToken cancellationToken)
    {
        var result = dialog.ShowDialog<T>(owner);
        using var closeOnCancel = cancellationToken.Register(() => Dispatcher.UIThread.Post(dialog.Close));
        return await result;
    }
}
