using Avalonia;
using Avalonia.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

internal static class UiErrorBoundary
{
    public static async Task RunUiAsync(Window owner, Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await ShowErrorAsync(owner, what, FormatError(exception));
        }
        catch (Exception exception)
        {
            var message = UiErrors.Failed($"{what} did not finish. Try again.", exception);
            await ShowErrorAsync(owner, what, message);
        }
    }

    // A dialog can close while git still runs for it. A closed window cannot own the error, and nobody waits for it.
    private static Task ShowErrorAsync(Window owner, string what, string message) =>
        owner.IsVisible ? new ErrorDialog($"{what} failed", message).ShowDialog(owner) : Task.CompletedTask;

    public static string FormatError(Exception exception)
    {
        if (exception is GitException gitException)
        {
            var error = gitException.StandardError.Trim();
            return error.Length > 0 ? error : gitException.Message;
        }

        return exception.Message;
    }
}
