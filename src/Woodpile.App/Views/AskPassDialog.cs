using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Returns the typed answer, or null when the user cancels or closes it.</summary>
public sealed class AskPassDialog : DialogBase
{
    public AskPassDialog(AskPassQuestion question)
        : base(question.Title, DialogSize.Small)
    {
        // No trimming: the host comes after the user name, which the URL can make as long as it likes.
        var prompt = new ScrollViewer
        {
            Content = new TextBlock { Text = question.Text, TextWrapping = TextWrapping.Wrap },
            MaxHeight = 160,
            AllowAutoHide = false,
            Padding = ScrollGutter,
        };
        Opened += (_, _) => Dispatcher.UIThread.Post(prompt.ScrollToEnd, DispatcherPriority.Loaded);
        var box = new TextBox();
        if (question.IsSecret)
        {
            box.PasswordChar = '\u2022';
        }

        WithHint(box, "Git gets this answer one time (SSH_ASKPASS).");
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(8),
            Children = { prompt, box, Hint("Woodpile does not save the answer.") },
        });
        SetInitialFocus(box);

        AddCancelButton("Cancel", () => Close(null));
        var confirmButton = AddPrimaryButton(question.ConfirmText, () => Close(box.Text));
        confirmButton.IsEnabled = false;
        box.TextChanged += (_, _) => confirmButton.IsEnabled = !string.IsNullOrEmpty(box.Text);
    }
}
