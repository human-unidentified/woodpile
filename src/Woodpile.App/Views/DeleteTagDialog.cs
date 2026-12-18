using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class DeleteTagDialog : DialogBase
{
    public DeleteTagDialog(string tagName)
        : base("Delete tag", tagName)
    {
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var remoteBox = new CheckBox { Content = "Also delete on origin", IsChecked = false };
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
