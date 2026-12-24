using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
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
        double messageFontSize,
        Func<string, string?> blockedReason)
        : base(title, new DialogSizing(640, 420, 560, 320, DialogResize.Both))
    {
        var messageBox = new TextBox
        {
            Text = initialMessage,
            AcceptsReturn = true,
            MinHeight = 120,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "mono" },
        };
        messageBox.FontFamily = messageFontFamily;
        messageBox.FontSize = messageFontSize;
        var guide = new ColumnGuideLine
        {
            Target = messageBox,
            Column = guideColumn,
            [!ColumnGuideLine.BrushProperty] = new DynamicResourceExtension("WpGuideBrush"),
            IsVisible = showGuide,
        };
        var reasonText = new TextBlock { Classes = { "caption", "warn" }, TextWrapping = TextWrapping.Wrap };
        SetBody(FormRows(0, LabeledFill("Commit message", new Grid { Children = { messageBox, guide } }), reasonText));
        Button? save = null;

        void UpdateCounter()
        {
            var subject = (messageBox.Text ?? string.Empty).Split('\n')[0].TrimEnd('\r');
            SetFooterText($"{subject.Length}/{guideColumn}", isError: subject.Length > guideColumn);
            var reason = blockedReason(messageBox.Text ?? string.Empty);
            reasonText.Text = reason;
            reasonText.IsVisible = reason is not null;
            if (save is not null)
            {
                save.IsEnabled = reason is null;
                ToolTip.SetTip(save, reason);
                ToolTip.SetShowOnDisabled(save, true);
            }
        }

        messageBox.TextChanged += (_, _) => UpdateCounter();
        AddCancelButton("Cancel", () => Close(null));
        save = AddPrimaryButton("Save", () => Close(messageBox.Text ?? string.Empty));
        UpdateCounter();
    }
}
