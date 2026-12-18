using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CommitMessageDialog : DialogBase
{
    public CommitMessageDialog(string title, string initialMessage)
        : base(title)
    {
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var messageBox = new TextBox
        {
            Text = initialMessage,
            AcceptsReturn = true,
            Height = 170,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontSize = ResourceDouble("UiFont12", 12),
        };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Commit message" },
                messageBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Save", () => Close(messageBox.Text ?? string.Empty));
    }
}
