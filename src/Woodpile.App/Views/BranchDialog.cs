using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Woodpile.App.Views;

public sealed class BranchDialog : Window
{
    public BranchDialog(string? selectedShortSha)
    {
        Title = "Create branch";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var nameBox = new TextBox { PlaceholderText = "New branch name" };
        var checkoutBox = new CheckBox { Content = "Checkout after creating", IsChecked = true };
        var useSelectedBox = new CheckBox
        {
            Content = $"Create at selected commit ({selectedShortSha})",
            IsVisible = selectedShortSha is not null,
            IsChecked = false,
        };

        var createButton = new Button { Content = "Create", IsDefault = true };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };

        createButton.Click += (_, _) => Close(new BranchDialogResult(
            nameBox.Text?.Trim() ?? string.Empty,
            checkoutBox.IsChecked == true,
            useSelectedBox.IsChecked == true && selectedShortSha is not null));
        cancelButton.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Branch name" },
                nameBox,
                checkoutBox,
                useSelectedBox,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancelButton, createButton },
                },
            },
        };
    }
}
