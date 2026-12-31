using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class ErrorDialog : DialogBase
{
    public ErrorDialog(string title, string message)
        : base(title, new DialogSizing(600, null, 520, 280, DialogResize.Both) { RemembersSize = false })
    {
        MaxHeight = 480;
        var output = new ScrollViewer
        {
            Padding = ScrollGutter,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Classes = { "mono", "text" },
            },
        };
        var heading = new TextBlock
        {
            Text = title,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "heading" },
        };
        var box = Box(output);
        Grid.SetRow(box, 1);
        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = UiTokens.Space(12),
        };
        body.Children.Add(heading);
        body.Children.Add(box);
        SetBody(body);

        var copyButton = AddFooterLeftButton("Copy", () => { });
        copyButton.Click += async (_, _) => await ClipboardCopy.TrySetTextAsync(this, message);
        AddCancelButton("Close", () => Close(), isDefault: true);
    }
}
