using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class MergeDialog : DialogBase
{
    public MergeDialog(string branchName, string currentBranch)
        : base("Merge branch", DialogSize.Small)
    {
        SetContext("Into", currentBranch);
        var noFastForwardBox = WithHint(new CheckBox
        {
            Content = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Create a merge commit (--no-ff)",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "Always creates a merge commit, also when a fast-forward is possible.",
                        FontSize = ResourceDouble("UiFont11", 11),
                        Foreground = ResourceBrush("WpMutedBrush"),
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
            },
            IsChecked = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Classes = { "opt" },
        }, "Always creates a merge commit, also when a fast-forward is possible.");
        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"Merge '{branchName}'?",
                    FontSize = ResourceDouble("UiFont13", 13),
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                },
                noFastForwardBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Merge", () => Close(new MergeDialogResult(noFastForwardBox.IsChecked == true)));
    }
}
