using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class NewTagDialog : DialogBase
{
    public NewTagDialog(string shortSha, string subject, string? pushRemote = null)
        : base("New tag", DialogSize.Medium)
    {
        var nameBox = new TextBox { PlaceholderText = "Tag name" };
        var messageBox = new TextBox
        {
            PlaceholderText = "Annotated tag message (optional)",
            AcceptsReturn = true,
            Height = 70,
            TextWrapping = TextWrapping.Wrap,
        };
        var pushBox = new CheckBox
        {
            Content = string.IsNullOrWhiteSpace(pushRemote) ? "Push tag" : $"Push tag to {pushRemote}",
            IsChecked = false,
            IsVisible = !string.IsNullOrWhiteSpace(pushRemote),
        };

        var form = Form();
        AddRow(form, "Name", nameBox);
        AddRow(form, "Target", new TextBlock
        {
            Text = $"{shortSha}  {subject}",
            Foreground = ResourceBrush("WpMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        });
        AddRow(form, "Message (optional)", messageBox);
        if (!string.IsNullOrWhiteSpace(pushRemote))
        {
            AddRow(form, string.Empty, pushBox);
        }

        SetBody(form);
        AddCancelButton("Cancel", () => Close(null));
        var createButton = AddPrimaryButton("Create", () => Close(new NewTagDialogResult(
            nameBox.Text?.Trim() ?? string.Empty,
            messageBox.Text?.Trim() ?? string.Empty,
            pushBox.IsChecked == true)));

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

            SetFooterText(valid ? null : "Enter a tag name.", isError: !valid);
            createButton.IsEnabled = valid;
        }

        nameBox.TextChanged += (_, _) => UpdateValidation();
        UpdateValidation();
    }
}
