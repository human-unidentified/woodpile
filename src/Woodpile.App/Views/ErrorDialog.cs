using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class ErrorDialog : DialogBase
{
    public ErrorDialog(string title, string message)
        : base(title)
    {
        Width = 580;
        SizeToContent = SizeToContent.Height;
        CanResize = true;

        SetBody(new TextBox
        {
            Text = message,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 300,
            FontSize = ResourceDouble("UiFont12", 12),
        });
        AddPrimaryButton("OK", () => Close(), isDefault: true, isCancel: true);
    }
}
