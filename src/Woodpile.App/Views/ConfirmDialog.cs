using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class ConfirmDialog : DialogBase
{
    public ConfirmDialog(string title, string message, string confirmText = "OK", bool dangerous = false)
        : base(title)
    {
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        SetBody(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        AddButton("Cancel", () => Close(false), DialogButtonKind.Outline, isCancel: true);
        if (dangerous)
        {
            AddDangerButton(confirmText, () => Close(true), isDefault: true);
        }
        else
        {
            AddPrimaryButton(confirmText, () => Close(true));
        }
    }
}
