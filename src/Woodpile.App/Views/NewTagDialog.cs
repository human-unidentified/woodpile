using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class NewTagDialog : DialogBase
{
    public NewTagDialog(string shortSha, string subject, string? pushRemote = null)
        : base("New tag")
    {
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var nameBox = new TextBox { PlaceholderText = "Tag name" };
        var messageBox = new TextBox
        {
            PlaceholderText = "Annotated tag message (optional)",
            AcceptsReturn = true,
            Height = 70,
            TextWrapping = TextWrapping.Wrap,
        };
        var pushBox = new CheckBox
        {
            Content = string.IsNullOrWhiteSpace(pushRemote) ? "Push tag" : $"Push tag to {pushRemote}",
            IsChecked = false,
            IsVisible = !string.IsNullOrWhiteSpace(pushRemote),
        };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Name" },
                nameBox,
                new TextBlock { Text = "Target commit" },
                new TextBlock
                {
                    Text = $"{shortSha}  {subject}",
                    Foreground = ResourceBrush("WpMutedBrush"),
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "Message (optional)" },
                messageBox,
                pushBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Create", () => Close(new NewTagDialogResult(
            nameBox.Text?.Trim() ?? string.Empty,
            messageBox.Text?.Trim() ?? string.Empty,
            pushBox.IsChecked == true)));
    }
}
