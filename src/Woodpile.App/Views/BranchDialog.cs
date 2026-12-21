using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class BranchDialog : DialogBase
{
    public BranchDialog(string? selectedShortSha, string? startBranch = null, string? startLabelText = null)
        : base("Create branch", DialogSize.Medium)
    {
        var nameBox = new TextBox { PlaceholderText = "New branch name" };
        var checkoutBox = new CheckBox { Content = "Checkout after creating", IsChecked = true };
        var useSelectedBox = new CheckBox
        {
            Content = $"Create at selected commit ({selectedShortSha})",
            IsVisible = selectedShortSha is not null,
            IsChecked = false,
        };

        var form = Form();
        AddRow(form, "Branch name", nameBox);
        if (startBranch is not null)
        {
            var startText = new TextBlock
            {
                Text = startLabelText ?? startBranch,
                FontFamily = Mono,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            AddRow(form, "Start from", startText);
        }

        AddRow(form, string.Empty, checkoutBox);
        if (selectedShortSha is not null)
        {
            AddRow(form, string.Empty, useSelectedBox);
        }

        SetBody(form);
        AddCancelButton("Cancel", () => Close(null));
        var createButton = AddPrimaryButton("Create", () => Close(new BranchDialogResult(
            nameBox.Text?.Trim() ?? string.Empty,
            checkoutBox.IsChecked == true,
            useSelectedBox.IsChecked == true && selectedShortSha is not null)));

        void UpdateValidation()
        {
            var valid = !string.IsNullOrWhiteSpace(nameBox.Text);
            if (valid)
            {
                nameBox.Classes.Remove("error");
            }
            else
            {
                nameBox.Classes.Add("error");
            }

            SetFooterText(valid ? null : "Enter a branch name.", isError: !valid);
            createButton.IsEnabled = valid;
        }

        nameBox.TextChanged += (_, _) => UpdateValidation();
        UpdateValidation();
    }
}
