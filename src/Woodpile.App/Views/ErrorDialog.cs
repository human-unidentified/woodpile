using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class ErrorDialog : DialogBase
{
    public ErrorDialog(string title, string message)
        : base(title, DialogSize.Medium)
    {
        var output = new ScrollViewer
        {
            MaxHeight = 140,
            Padding = ScrollGutter,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = message,
                FontFamily = Mono,
                FontSize = ResourceDouble("UiFont12", 12),
                Foreground = ResourceBrush("WpTextBrush"),
                TextWrapping = TextWrapping.Wrap,
            },
        };
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = ResourceDouble("UiFont16", 16),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(Box(output));
        SetBody(body);

        var copyButton = AddFooterLeftButton("Copy", () => { });
        copyButton.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            {
                return;
            }

            try
            {
                await clipboard.SetTextAsync(message);
            }
            catch (Exception)
            {
            }
        };
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);
    }
}
