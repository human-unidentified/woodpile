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
        var remoteBox = Option(
            string.IsNullOrWhiteSpace(remoteName) ? "Also delete on remote" : $"Also delete on {remoteName}",
            null,
            false,
            "Also deletes the tag on the remote repository (git push <remote> --delete refs/tags/<tag>).");
        remoteBox.IsVisible = !string.IsNullOrWhiteSpace(remoteName);
        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete tag '{tagName}'?",
                    FontSize = ResourceDouble("UiFont16", 16),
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
