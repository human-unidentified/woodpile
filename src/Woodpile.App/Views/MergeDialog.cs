using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class MergeDialog : DialogBase
{
    public MergeDialog(string branchName, string currentBranch)
        : base("Merge branch")
    {
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var noFastForwardBox = new CheckBox
        {
            Content = "Create a merge commit (--no-ff)",
            IsChecked = false,
        };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = $"Merge '{branchName}' into '{currentBranch}'?",
                    TextWrapping = TextWrapping.Wrap,
                },
                noFastForwardBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Merge", () => Close(new MergeDialogResult(noFastForwardBox.IsChecked == true)));
    }
}
