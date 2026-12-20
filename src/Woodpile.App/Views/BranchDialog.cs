using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class BranchDialog : DialogBase
{
    public BranchDialog(string? selectedShortSha, string? startBranch = null, string? startLabelText = null)
        : base("Create branch")
    {
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var nameBox = new TextBox { PlaceholderText = "New branch name" };
        var checkoutBox = new CheckBox { Content = "Checkout after creating", IsChecked = true };
        var startLabel = new TextBlock
        {
            Text = startLabelText ?? $"From branch: {startBranch}",
            IsVisible = startBranch is not null,
        };
        var useSelectedBox = new CheckBox
        {
            Content = $"Create at selected commit ({selectedShortSha})",
            IsVisible = selectedShortSha is not null,
            IsChecked = false,
        };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                startLabel,
                new TextBlock { Text = "Branch name" },
                nameBox,
                checkoutBox,
                useSelectedBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Create", () => Close(new BranchDialogResult(
            nameBox.Text?.Trim() ?? string.Empty,
            checkoutBox.IsChecked == true,
            useSelectedBox.IsChecked == true && selectedShortSha is not null)));
    }
}
