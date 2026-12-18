using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Woodpile.App.Views;

public sealed class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText = "OK", bool dangerous = false)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var ok = new Button { Content = confirmText, IsDefault = true };
        if (dangerous)
        {
            ok.Classes.Add("danger");
        }

        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok },
                },
            },
        };
    }
}
