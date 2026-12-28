using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Woodpile.App;

internal static class ClipboardCopy
{
    public static async Task<bool> TrySetTextAsync(Visual source, string? text, Action<Exception>? onError = null)
    {
        if (string.IsNullOrEmpty(text) || TopLevel.GetTopLevel(source)?.Clipboard is not { } clipboard)
        {
            return false;
        }

        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception exception)
        {
            onError?.Invoke(exception);
            return false;
        }
    }
}
