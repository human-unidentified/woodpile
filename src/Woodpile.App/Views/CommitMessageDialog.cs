using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.Controls;

namespace Woodpile.App.Views;

public sealed class CommitMessageDialog : DialogBase
{
    public CommitMessageDialog(
        string title,
        string initialMessage,
        int guideColumn,
        bool showGuide,
        FontFamily messageFontFamily,
        double messageFontSize)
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
        messageBox.FontFamily = messageFontFamily;
        messageBox.FontSize = messageFontSize;
        var guide = new ColumnGuideLine
        {
            Target = messageBox,
            Column = guideColumn,
            Brush = ResourceBrush("WpGuideBrush"),
            IsVisible = showGuide,
        };
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(8),
            Children =
            {
                new TextBlock { Text = "Commit message" },
                new Grid { Children = { messageBox, guide } },
            },
        });

        void UpdateCounter()
        {
            var subject = (messageBox.Text ?? string.Empty).Split('\n')[0].TrimEnd('\r');
            SetFooterText($"{subject.Length}/{guideColumn}", isError: subject.Length > guideColumn);
        }

        messageBox.TextChanged += (_, _) => UpdateCounter();
        UpdateCounter();
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Save", () => Close(messageBox.Text ?? string.Empty));
    }
}
