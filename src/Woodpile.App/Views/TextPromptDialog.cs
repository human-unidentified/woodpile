using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class TextPromptDialog : DialogBase
{
    public TextPromptDialog(string title, string label, string initialValue = "")
        : base(title)
    {
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var box = new TextBox { Text = initialValue };
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = label },
                box,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("OK", () => Close(box.Text?.Trim() ?? string.Empty));
    }
}
