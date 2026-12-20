using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CheckoutRemoteDialog : DialogBase
{
    public CheckoutRemoteDialog(
        string remoteBranchName,
        string initialLocalBranch,
        IReadOnlyList<string> existingLocalBranches)
        : base("Checkout remote branch")
    {
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var remoteBranchBox = new TextBox { Text = remoteBranchName, IsReadOnly = true };
        var localBranchBox = new TextBox { Text = initialLocalBranch, PlaceholderText = "Local branch name" };
        var existingHint = new TextBlock
        {
            Foreground = ResourceBrush("WpWarnBrush"),
            FontSize = ResourceDouble("UiFont12", 12),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        var trackBox = new CheckBox { Content = "Track remote branch", IsChecked = true };
        SetBody(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Remote branch" },
                remoteBranchBox,
                new TextBlock { Text = "Local branch name", Margin = new Thickness(0, 4, 0, 0) },
                localBranchBox,
                existingHint,
                trackBox,
            },
        });

        var existingNames = existingLocalBranches.ToHashSet(StringComparer.Ordinal);
        Button? checkoutButton = null;
        bool IsExisting() => existingNames.Contains(localBranchBox.Text?.Trim() ?? string.Empty);
        void UpdateState()
        {
            var name = localBranchBox.Text?.Trim() ?? string.Empty;
            var exists = name.Length > 0 && existingNames.Contains(name);
            existingHint.IsVisible = exists;
            existingHint.Text = exists ? $"Branch '{name}' already exists. Checkout switches to it." : string.Empty;
            trackBox.IsEnabled = !exists && name.Length > 0;
            if (checkoutButton is not null)
            {
                checkoutButton.IsEnabled = name.Length > 0;
            }
        }

        localBranchBox.TextChanged += (_, _) => UpdateState();
        AddCancelButton("Cancel", () => Close(null));
        checkoutButton = AddPrimaryButton("Checkout", () => Close(new CheckoutRemoteDialogResult(
            localBranchBox.Text?.Trim() ?? string.Empty,
            trackBox.IsChecked == true,
            IsExisting())));
        UpdateState();
        Opened += (_, _) =>
        {
            localBranchBox.Focus();
            localBranchBox.SelectAll();
        };
    }
}
