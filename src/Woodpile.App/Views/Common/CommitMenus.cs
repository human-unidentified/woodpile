using Avalonia.Controls;

namespace Woodpile.App.Views;

/// <summary>Context menu parts that the commit details and the commit window share.</summary>
internal static class CommitMenus
{
    public static void ShowMessageMenu(
        SelectableTextBlock text,
        string message,
        Func<string, Task> copyText,
        Func<Func<Task>, string, Task> run)
    {
        var flyout = new MenuFlyout();
        var copy = new MenuItem { Header = "Copy", IsEnabled = text.CanCopy };
        copy.Click += (_, _) => text.Copy();
        flyout.Items.Add(copy);
        var copyMessage = new MenuItem { Header = "Copy message", IsEnabled = message.Length > 0 };
        copyMessage.Click += async (_, _) => await run(() => copyText(message), "Copy message");
        flyout.Items.Add(copyMessage);
        flyout.ShowAt(text, showAtPointer: true);
    }
}
