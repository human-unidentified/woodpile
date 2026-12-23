using Woodpile.Git.Running;
using Woodpile.Git.Search;

namespace Woodpile.App.ViewModels;

internal static class UiErrors
{
    public static string Failed(string summary, Exception exception)
    {
        (Avalonia.Application.Current as App)?.LogCritical(summary, exception);
        return $"{summary} Details are in the log file.";
    }

    /// <summary>The text of git when it wrote one, else the message.</summary>
    public static string Format(Exception exception) =>
        exception is GitException git && git.StandardError.Trim() is { Length: > 0 } error ? error : exception.Message;

    public static string HistoryFailed(Exception exception) =>
        exception is Sha256NotSupportedException
            ? exception.Message
            : Failed("Could not load the history. Try again.", exception);
}
