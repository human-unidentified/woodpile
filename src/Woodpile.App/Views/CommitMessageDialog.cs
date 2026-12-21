using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;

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
            Classes = { "mono" },
        };
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(8),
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
