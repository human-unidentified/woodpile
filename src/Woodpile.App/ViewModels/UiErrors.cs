using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

internal static class UiErrors
{
    public static string Failed(FileLog? log, string summary, Exception exception)
    {
        log?.Error("app", $"{summary}: {exception}");
        return Message(summary);
    }

    /// <summary>The text for the user. The caller writes the error to the log.</summary>
    public static string Message(string summary) => $"{summary} Details are in the log file.";

    /// <summary>The text of git when it wrote one, else the message. A git error can get a hint after an empty line.</summary>
    public static string Format(Exception exception)
    {
        if (exception is GitException git && git.StandardError.Trim() is { Length: > 0 } error)
        {
            return GitErrorHints.For(error, OperatingSystem.IsWindows()) is { } hint
                ? $"{error}{Environment.NewLine}{Environment.NewLine}{hint}"
                : error;
        }

        return exception.Message;
    }

    public static string HistoryFailed(FileLog? log, Exception exception) =>
        exception is Sha256NotSupportedException
            ? exception.Message
            : Failed(log, "Could not load the history. Try again.", exception);
}
