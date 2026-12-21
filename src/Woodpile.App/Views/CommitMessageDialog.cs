using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CommitMessageDialog : DialogBase
{
    public CommitMessageDialog(string title, string initialMessage)
        : base(title, DialogSize.Medium)
    {
        var messageBox = new TextBox
        {
            Text = initialMessage,
            AcceptsReturn = true,
            Height = 170,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = Mono,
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

        void UpdateCounter()
        {
            var subject = (messageBox.Text ?? string.Empty).Split('\n')[0].TrimEnd('\r');
            SetFooterText($"{subject.Length}/72", isError: subject.Length > 72);
        }

        messageBox.TextChanged += (_, _) => UpdateCounter();
        UpdateCounter();
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Save", () => Close(messageBox.Text ?? string.Empty));
    }
}
