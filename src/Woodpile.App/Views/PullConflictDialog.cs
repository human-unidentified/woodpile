using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Woodpile.App.Views;

public sealed class PullConflictDialog : Window
{
    public PullConflictDialog(string message)
    {
        Title = "Pull";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var merge = new Button { Content = "Merge" };
        var rebase = new Button { Content = "Rebase" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        merge.Click += (_, _) => Close("Merge");
        rebase.Click += (_, _) => Close("Rebase");
        cancel.Click += (_, _) => Close(null);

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
                    Children = { cancel, rebase, merge },
                },
            },
        };
    }
}
