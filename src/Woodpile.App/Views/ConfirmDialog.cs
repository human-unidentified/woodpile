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
        var cancelButton = AddButton(
            "Cancel",
            () => Close(false),
            DialogButtonKind.Outline,
            isDefault: dangerous,
            isCancel: true);
        if (dangerous)
        {
            AddDangerButton(confirmText, () => Close(true));
            Opened += (_, _) => cancelButton.Focus();
        }
        else
        {
            AddPrimaryButton(confirmText, () => Close(true));
        }
    }
}
