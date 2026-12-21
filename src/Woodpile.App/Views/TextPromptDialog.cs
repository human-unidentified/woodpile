using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class TextPromptDialog : DialogBase
{
    public TextPromptDialog(string title, string label, string initialValue = "", string confirmText = "Save")
        : base(title, DialogSize.Small)
    {
        var box = new TextBox { Text = initialValue };
        var field = WithHint(new StackPanel
        {
            Spacing = UiTokens.Space(8),
            Children =
            {
                new TextBlock { Text = label, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                box,
            },
        }, "Enter the new value to use when you confirm.");
        SetBody(field);
        SetInitialFocus(box, selectAll: true);
        AddCancelButton("Cancel", () => Close(null));
        var submitButton = AddPrimaryButton(confirmText, () => Close(box.Text?.Trim() ?? string.Empty));

        void UpdateValidation()
        {
            var valid = !string.IsNullOrWhiteSpace(box.Text);
            if (valid)
            {
                box.Classes.Remove("error");
            }
            else
            {
                box.Classes.Add("error");
            }

            SetFooterText(valid ? null : "Enter a value.", isError: !valid);
            submitButton.IsEnabled = valid;
        }

        box.TextChanged += (_, _) => UpdateValidation();
        UpdateValidation();
    }
}
