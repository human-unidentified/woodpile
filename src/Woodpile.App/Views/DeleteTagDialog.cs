using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class DeleteTagDialog : DialogBase
{
    public DeleteTagDialog(string tagName, string? remoteName = null)
        : base("Delete tag", tagName)
    {
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var remoteBox = new CheckBox
        {
            Content = string.IsNullOrWhiteSpace(remoteName) ? "Also delete on remote" : $"Also delete on {remoteName}",
            IsChecked = false,
            IsVisible = !string.IsNullOrWhiteSpace(remoteName),
        };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete tag '{tagName}'?",
                    TextWrapping = TextWrapping.Wrap,
                },
                remoteBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddDangerButton("Delete", () => Close(new DeleteTagDialogResult(remoteBox.IsChecked == true)));
    }
}
