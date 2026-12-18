using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class StashDialog : DialogBase
{
    public StashDialog()
        : base("Stash changes")
    {
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var messageBox = new TextBox { PlaceholderText = "Message (optional)" };
        var untrackedBox = new CheckBox { Content = "Include untracked files", IsChecked = false };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Message" },
                messageBox,
                untrackedBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Stash", () => Close(new StashDialogResult(
            messageBox.Text?.Trim() ?? string.Empty,
            untrackedBox.IsChecked == true)));
    }
}
