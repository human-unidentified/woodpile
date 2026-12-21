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
            await new ErrorDialog($"{what} failed", FormatError(exception)).ShowDialog(owner);
        }
        catch (Exception exception)
        {
            var message = UiErrors.Failed($"{what} did not finish. Try again.", exception);
            await new ErrorDialog($"{what} failed", message).ShowDialog(owner);
        }
    }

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
