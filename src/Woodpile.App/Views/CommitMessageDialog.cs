using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class CommitMessageDialog : DialogBase
{
    public CommitMessageDialog(CommitMessageDialogRequest request)
        : base(request.Title, new DialogSizing(640, 420, 560, 320, DialogResize.Both))
    {
        var messageBox = new TextBox
        {
            Text = request.InitialMessage,
            AcceptsReturn = true,
            MinHeight = 120,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "mono" },
        };
        var typeface = request.Font.ToTypeface();
        messageBox.FontFamily = typeface.FontFamily;
        messageBox.FontSize = request.Font.Size;
        var guide = new ColumnGuideLine
        {
            Target = messageBox,
            Column = request.GuideColumn,
            [!ColumnGuideLine.BrushProperty] = new DynamicResourceExtension("WpGuideBrush"),
            IsVisible = request.ShowGuide,
        };
        var reasonText = new TextBlock { Classes = { "caption", "warn" }, TextWrapping = TextWrapping.Wrap };
        SetBody(FormRows(0, LabeledFill("Commit message", new Grid { Children = { messageBox, guide } }), reasonText));
        Button? save = null;

        void UpdateCounter()
        {
            var subject = (messageBox.Text ?? string.Empty).Split('\n')[0].TrimEnd('\r');
            SetFooterText($"{subject.Length}/{request.GuideColumn}", isError: subject.Length > request.GuideColumn);
            var reason = request.BlockedReason(messageBox.Text ?? string.Empty);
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
