namespace Woodpile.App.ViewModels;

internal static class UiErrors
{
    public static string Failed(string summary, Exception exception)
    {
        (Avalonia.Application.Current as App)?.LogCritical(summary, exception);
        return $"{summary} Details are in the log file.";
    }
}
