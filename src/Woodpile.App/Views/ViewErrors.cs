using Avalonia;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

internal static class ViewErrors
{
    public static string Failed(string summary, Exception exception)
    {
        (Application.Current as App)?.LogCritical(summary, exception);
        return UiErrors.Message(summary);
    }
}
