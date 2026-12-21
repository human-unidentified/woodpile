using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class MergeDialog : DialogBase
{
    public MergeDialog(string branchName, string currentBranch)
        : base("Merge branch", DialogSize.Small)
    {
        SetContext("Into", currentBranch);
        var noFastForwardBox = Option(
            "Create a merge commit (--no-ff)",
            "Always creates a merge commit, also when a fast-forward is possible.",
            false,
            "Always creates a merge commit, also when a fast-forward is possible.");
        SetBody(new StackPanel
        {
            Spacing = 24,
            Children =
            {
                new TextBlock
                {
                    Text = $"Merge '{branchName}'?",
                    TextWrapping = TextWrapping.Wrap,
                },
                noFastForwardBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Merge", () => Close(new MergeDialogResult(noFastForwardBox.IsChecked == true)));
    }
}
