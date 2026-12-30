using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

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
            "Also deletes the remote tag if it is the same as your local tag (git push --force-with-lease <remote> :refs/tags/<tag>).");
        remoteBox.IsVisible = !string.IsNullOrWhiteSpace(remoteName);
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(12),
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete tag '{tagName}'?",
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "heading" },
                },
                remoteBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null), isDefault: true);
        AddDangerButton("Delete tag", () => Close(new DeleteTagDialogResult(remoteBox.IsChecked == true)));
    }
}
