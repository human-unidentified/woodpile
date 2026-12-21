using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class DeleteTagDialog : DialogBase
{
    public DeleteTagDialog(string tagName, string? remoteName = null)
        : base("Delete tag", DialogSize.Small)
    {
        SetContext("Tag", tagName);
        var remoteBox = WithHint(new CheckBox
        {
            Content = string.IsNullOrWhiteSpace(remoteName) ? "Also delete on remote" : $"Also delete on {remoteName}",
            IsChecked = false,
            IsVisible = !string.IsNullOrWhiteSpace(remoteName),
        }, "Also deletes the tag on the remote repository (git push <remote> --delete refs/tags/<tag>).");
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete tag '{tagName}'?",
                    FontSize = ResourceDouble("UiFont13", 13),
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                },
                remoteBox,
            },
        });
        var cancelButton = AddCancelButton("Cancel", () => Close(null), isDefault: true);
        AddDangerButton("Delete tag", () => Close(new DeleteTagDialogResult(remoteBox.IsChecked == true)));
        Opened += (_, _) => cancelButton.Focus();
    }
}
